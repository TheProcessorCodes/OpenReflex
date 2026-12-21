"""tests/mxunleashed_import/models/pydump.py <tools dir> <extracted root> <step>
The lines `MxuModels.dll dump <extracted root> <step>` prints, from the Python decoders of the MX Unleashed study (<tools dir>/psg.py,
pst.py; numpy): every <step>th .psg and .pst (relative paths in ordinal order) with its counts, bounds and the MD5 of what was decoded -
positions, normals, uvs as float32, colours as the PC's D3DCOLOR bytes (B, G, R, A, each x 2, at most 255), palette slots (w / 16 - 1) on skinned models,
and the triangle list (psg.strip_tris: a strip per VU1 buffer, odd triangles turned, none ending at an ADC vertex)."""
import hashlib, os, sys
import numpy as np
sys.path.insert(0, sys.argv[1])
import psg, pst

def files(root, ext):
    out = []
    for d, _, names in os.walk(root):
        for n in names:
            if n.lower().endswith(ext): out.append(os.path.relpath(os.path.join(d, n), root).replace('\\', '/'))
    return sorted(out)

class Md5:
    def __init__(self): self.h = hashlib.md5(); self.n = 0
    def add(self, b): self.h.update(b); self.n += len(b)
    def f32(self, values): self.add(np.asarray(values, '<f8').astype('<f4').tobytes())
    def __str__(self): return self.h.hexdigest()[:16] if self.n else '-'

def main(root, step):
    out = []
    names = files(root, '.psg')
    for k in range(0, len(names), step):
        d = open(os.path.join(root, names[k]), 'rb').read(); m = psg.parse(d)
        pos, nrm, uv, uv2, col, bone, tri = Md5(), Md5(), Md5(), Md5(), Md5(), Md5(), Md5()
        allpos = []; verts = tris = surfaces = 0
        for g in m['groups']:
            for s in g['surfaces']:
                V = []; T = []
                for b in psg.decode_surface(d, s, m['quant']):
                    base = len(V); V += b['verts']
                    T += [(base + a, base + bb, base + c) for a, bb, c in psg.strip_tris(b['verts'])]
                surfaces += 1; verts += len(V); tris += len(T)
                p = np.array([v['pos'] for v in V], '<f8').reshape(-1, 3).astype('<f4'); allpos.append(p)
                pos.add(p.tobytes()); tri.add(np.array(T, '<i4').tobytes())
                if any('nrm' in v for v in V): nrm.f32([v.get('nrm', (0, 1, 0)) for v in V])
                if any('uv' in v for v in V): uv.f32([v.get('uv', (0, 0)) for v in V])
                if any('uv2' in v for v in V): uv2.f32([v.get('uv2', (0, 0)) for v in V])
                if any('col' in v for v in V):
                    c = np.array([v.get('col', (64, 64, 64, 128)) for v in V], '<i4').reshape(-1, 4) & 255
                    col.add(np.minimum(c[:, [2, 1, 0, 3]] * 2, 255).astype(np.uint8).tobytes())
                if m['skinned']: bone.f32([((v['w'] & 0x7fff) >> 4) - 1 for v in V])
        line = 'psg %s g=%d s=%d v=%d t=%d n=%d tex=%s pal=%s' % (names[k], len(m['groups']), surfaces, verts, tris, len(m['nodes']), ','.join(m['textures']),
                                                            '/'.join(bytes(p).hex().upper() for p in m['palettes']) if m['skinned'] else '-')
        if verts:
            a = np.concatenate(allpos)
            line += ' b=' + ','.join('%.3f' % x for x in list(a.min(0)) + list(a.max(0)))
        out.append(line + ' pos=%s nrm=%s uv=%s uv2=%s col=%s bone=%s tri=%s' % (pos, nrm, uv, uv2, col, bone, tri))
    names = files(root, '.pst')
    for k in range(0, len(names), step):
        try: img, _ = pst.decode(open(os.path.join(root, names[k]), 'rb').read())
        except ValueError: out.append('pst %s none' % names[k]); continue
        h = Md5(); h.add(np.ascontiguousarray(img).tobytes())
        out.append('pst %s %dx%d rgba=%s' % (names[k], img.shape[1], img.shape[0], h))
    sys.stdout.buffer.write(('\n'.join(out) + '\n').encode('utf-8'))

main(sys.argv[2], int(sys.argv[3]))
