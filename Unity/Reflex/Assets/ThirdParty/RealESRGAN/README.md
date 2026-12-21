# Third-party: Real-ESRGAN weights (Unleashed rider gear texture enhancer)

`Resources/UnGearEnhance/realesr-general-dn50-x4.bytes` holds the weights of the 4x super-resolution network that the MX vs ATV
Unleashed rider gear import runs over the disc's small gear textures on the player's machine
(`Scripts/Content/UnleashedImport/UnGearEnhance*.cs`, `Shaders/Resources/UnGearEnhance.compute`; method and measurements in
`core/plan/UNLEASHED_IMPORT.md`, "Rider gear: texture enhancement").

- Project: Real-ESRGAN by Xintao Wang et al., https://github.com/xinntao/Real-ESRGAN
- Licence: **BSD 3-Clause** (code and released models; the model files are published as assets of the repository's own release).
  Full text: `Resources/UnGearEnhance/LICENSE.txt` (kept in a Resources folder so it ships inside every build).
- Network: SRVGGNetCompact (64 features, 32 body convolutions, PReLU, 4x pixel shuffle), `realesrgan/archs/srvgg_arch.py`.
- Sources (release v0.2.5.0, downloaded 2026-12-16):

| File | URL | SHA-256 |
|---|---|---|
| realesr-general-x4v3.pth | https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesr-general-x4v3.pth | 8dc7edb9ac80ccdc30c3a5dca6616509367f05fbc184ad95b731f05bece96292 |
| realesr-general-wdn-x4v3.pth | https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesr-general-wdn-x4v3.pth | 1641f8c4464b9f097c9fdda5589273713f67cf59f3d909e0bd688f0cee269dca |

- Modification: the two models' parameters blended 50/50 (Real-ESRGAN's own "denoise strength" DNI interpolation,
  `0.5 * general + 0.5 * wdn`, every tensor), rounded to IEEE half floats and written in a small raw format (header `RXSR`,
  version 1, features 64, convolutions 32, scale 4, value count; then the values in PyTorch order; reader:
  `UnGearSrModel.Parse`). Script: `tools/ungear_enhance/ungear_enhance_ref.py export`.
- Shipped file: `realesr-general-dn50-x4.bytes`, 2,426,616 bytes, SHA-256
  `da2fcd2fa3ecdc74c929628934e278cefbc5c4c8dd042543c4e8fb63d880ba9c`.
