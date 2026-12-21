"""Unleashed rider gear texture enhancer: weight export and the reference pipeline (what UnGearEnhance*.cs does in the game).

Needs Python 3 with torch (CPU is enough), numpy and Pillow, in a venv of its own. The two Real-ESRGAN v0.2.5.0 models
(realesr-general-x4v3.pth, realesr-general-wdn-x4v3.pth, URLs and hashes in Unity/Reflex/Assets/ThirdParty/RealESRGAN/README.md)
in <models dir>.

  python ungear_enhance_ref.py export <models dir> <out .bytes>         the shipped weight file (blend 0.5, half floats)
  python ungear_enhance_ref.py enhance <models dir> <out dir> <png...>  the reference result of each texture (RGBA PNG, 4x)
"""
import os, sys, struct
import numpy as np
import torch, torch.nn as nn, torch.nn.functional as F
from PIL import Image

DENOISE = 0.5          # weight of the wdn model (Real-ESRGAN's DNI "denoise strength")
TILE, HALO = 512, 16   # UnGearSrEnhancer.MaxTile / Halo
SIGMA = 6.0            # UnGearSrEnhancer.AnchorSigma


class SRVGG(nn.Module):  # Real-ESRGAN's SRVGGNetCompact (BSD-3-Clause), prelu
    def __init__(self, nf=64, nc=32, up=4):
        super().__init__()
        self.up = up
        b = [nn.Conv2d(3, nf, 3, 1, 1), nn.PReLU(nf)]
        for _ in range(nc):
            b += [nn.Conv2d(nf, nf, 3, 1, 1), nn.PReLU(nf)]
        b += [nn.Conv2d(nf, 3 * up * up, 3, 1, 1)]
        self.body = nn.ModuleList(b)
        self.ps = nn.PixelShuffle(up)

    def forward(self, x):
        o = x
        for m in self.body:
            o = m(o)
        return self.ps(o) + F.interpolate(x, scale_factor=self.up, mode="nearest")


def model(models_dir):
    def sd(n):
        d = torch.load(os.path.join(models_dir, n), map_location="cpu")
        return d.get("params", d)
    a, b = sd("realesr-general-x4v3.pth"), sd("realesr-general-wdn-x4v3.pth")
    m = SRVGG()
    m.body.load_state_dict({k.replace("body.", ""): ((1 - DENOISE) * a[k] + DENOISE * b[k]).half().float() for k in a})
    return m.eval()


def export(m, path):
    convs = [l for l in m.body if isinstance(l, nn.Conv2d)]
    prelus = [l for l in m.body if isinstance(l, nn.PReLU)]
    vals = []
    for i, c in enumerate(convs):
        vals += [c.weight.detach().numpy().ravel(), c.bias.detach().numpy().ravel()]
        if i < len(prelus):
            vals.append(prelus[i].weight.detach().numpy().ravel())
    v = np.concatenate(vals).astype(np.float16)
    with open(path, "wb") as f:
        f.write(b"RXSR" + struct.pack("<5i", 1, 64, len(convs) - 2, 4, v.size) + v.tobytes())


def net_tiled(m, rgb, s=4):
    h, w = rgb.shape[:2]
    pad = np.pad(rgb, ((HALO, HALO), (HALO, HALO), (0, 0)), mode="edge")
    out = np.zeros((h * s, w * s, 3), np.float32)
    for y0 in range(0, h, TILE):
        for x0 in range(0, w, TILE):
            y1, x1 = min(y0 + TILE, h), min(x0 + TILE, w)
            t = pad[y0:y1 + 2 * HALO, x0:x1 + 2 * HALO]
            with torch.no_grad():
                y = m(torch.from_numpy(t.transpose(2, 0, 1)[None].copy()))[0].numpy().transpose(1, 2, 0)
            out[y0 * s:y1 * s, x0 * s:x1 * s] = y[HALO * s:(HALO + y1 - y0) * s, HALO * s:(HALO + x1 - x0) * s]
    return out


def blur_reflect(a, sigma):  # OpenCV BORDER_REFLECT (fedcba|abcdef)
    r = int(np.ceil(sigma * 3)); x = np.arange(-r, r + 1); k = np.exp(-x * x / (2 * sigma * sigma)); k /= k.sum()
    def idx(n):
        i = np.arange(n)[:, None] + np.arange(-r, r + 1)[None]
        for _ in range(4):
            i = np.where(i < 0, -i - 1, np.where(i >= n, 2 * n - i - 1, i))
        return np.clip(i, 0, n - 1)
    h, w = a.shape[:2]
    t = (a[:, idx(w)] * k[None, None, :, None]).sum(2)
    return (t[idx(h)] * k[None, :, None, None]).sum(1)


def up_bilinear(a, s):  # pixel centres (x + 0.5) / s - 0.5, edges clamped
    h, w = a.shape[:2]
    def c(n):
        x = np.clip((np.arange(n * s) + 0.5) / s - 0.5, 0, n - 1); i0 = np.floor(x).astype(int)
        return i0, np.minimum(i0 + 1, n - 1), (x - i0).astype(np.float32)
    y0, y1, fy = c(h); x0, x1, fx = c(w)
    ex = (slice(None),) + (None,) * (a.ndim - 1)
    r = a[y0] * (1 - fy)[ex] + a[y1] * fy[ex]
    ex2 = (None, slice(None)) + (None,) * (a.ndim - 2)
    return r[:, x0] * (1 - fx)[ex2] + r[:, x1] * fx[ex2]


def enhance(m, rgba, s=4):
    src = rgba[..., :3].astype(np.float32) / 255
    out = net_tiled(m, src, s)
    h, w = src.shape[:2]
    back = out.reshape(h, s, w, s, 3).mean((1, 3))
    out = np.clip(out + up_bilinear(blur_reflect(src - back, SIGMA).astype(np.float32), s), 0, 1)
    a = rgba[..., 3]
    if (a == 255).all():
        A = np.full((h * s, w * s), 255, np.uint8)
    else:
        u = up_bilinear(a.astype(np.float32), s)
        A = np.where(u >= 127.5, 255, 0).astype(np.uint8) if np.isin(a, [0, 255]).all() else np.clip(np.floor(u + 0.5), 0, 255).astype(np.uint8)
    return np.dstack([np.floor(out * 255 + 0.5).astype(np.uint8), A])


if __name__ == "__main__":
    cmd, md = sys.argv[1], sys.argv[2]
    m = model(md)
    if cmd == "export":
        export(m, sys.argv[3])
    elif cmd == "enhance":
        os.makedirs(sys.argv[3], exist_ok=True)
        for p in sys.argv[4:]:
            Image.fromarray(enhance(m, np.array(Image.open(p).convert("RGBA")))).save(os.path.join(sys.argv[3], os.path.basename(p)))
    else:
        sys.exit(__doc__)
