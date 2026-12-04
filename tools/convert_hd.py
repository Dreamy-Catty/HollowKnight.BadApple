import sys, subprocess, struct
import numpy as np
import imageio_ffmpeg

if len(sys.argv) != 4:
    raise SystemExit('Usage: python tools/convert_hd.py <960x720-video> <reference.bam> <output.bam>')
src, reference, out = sys.argv[1:4]
ff = imageio_ffmpeg.get_ffmpeg_exe()
ref = open(reference, 'rb')
magic = ref.read(4)
w, h, count, fps = struct.unpack('<iiif', ref.read(16))
if magic != b'BAM1' or (w, h) != (480, 360) or fps != 30:
    raise ValueError('Expected the 480x360, 30 fps reference BAM')
offsets = []
for _ in range(count):
    n = struct.unpack('<i', ref.read(4))[0]
    offsets.append((ref.tell(), n))
    ref.seek(n, 1)

def reference_frame(index):
    offset, size = offsets[min(index, count-1)]
    ref.seek(offset)
    data = ref.read(size)
    values, lengths = [], []
    pos = 0
    while pos < len(data):
        value = data[pos]; pos += 1
        length = shift = 0
        while True:
            b = data[pos]; pos += 1
            length |= (b & 127) << shift
            shift += 7
            if b < 128: break
        values.append(value); lengths.append(length)
    return np.repeat(np.asarray(values, dtype=np.uint8), lengths).reshape(h, w)

def encode(flat):
    idx = np.r_[0, np.flatnonzero(flat[1:] != flat[:-1]) + 1, flat.size]
    values = flat[idx[:-1]]
    lengths = np.diff(idx).astype(np.uint32)
    widths = 1 + (lengths >= 128) + (lengths >= 16384)
    offsets = np.r_[0, np.cumsum(widths[:-1] + 1)]
    offsets = offsets + np.arange(len(offsets))
    buf = np.empty(int(np.sum(widths + 2)), dtype=np.uint8)
    buf[offsets] = values & 255
    buf[offsets+1] = values >> 8
    buf[offsets+2] = (lengths & 127) | np.where(lengths >= 128, 128, 0)
    mask = lengths >= 128
    buf[offsets[mask]+3] = ((lengths[mask] >> 7) & 127) | np.where(lengths[mask] >= 16384, 128, 0)
    mask = lengths >= 16384
    buf[offsets[mask]+4] = (lengths[mask] >> 14) & 127
    return buf.tobytes()

proc = subprocess.Popen([ff, '-v', 'error', '-i', src, '-vf', 'fps=30,format=gray', '-f', 'rawvideo', '-'], stdout=subprocess.PIPE)
frames = fallback = 0
with open(out, 'wb') as f:
    f.write(b'BAM2' + struct.pack('<iiif', 960, 720, 0, 30.0))
    while True:
        raw = proc.stdout.read(960*720)
        if len(raw) != 960*720: break
        img = np.flipud(np.frombuffer(raw, np.uint8).reshape(720, 960))
        original = reference_frame(frames)
        transparent = original == 0
        bright = img[::2, ::2] >= 128
        agree = np.mean(bright == transparent)
        if max(agree, 1-agree) < .90 or not transparent.any() or transparent.all():
            source_alpha = (original != 0).astype(np.float32)
            padded = np.pad(source_alpha, 1, mode='edge')
            rows = np.arange(720) * .5 + .75
            cols = np.arange(960) * .5 + .75
            iy, ix = rows.astype(int), cols.astype(int)
            fy, fx = rows - iy, cols - ix
            top = padded[iy[:, None], ix[None, :]] * (1-fx) + padded[iy[:, None], ix[None, :]+1] * fx
            bottom = padded[iy[:, None]+1, ix[None, :]] * (1-fx) + padded[iy[:, None]+1, ix[None, :]+1] * fx
            opacity = top * (1-fy[:, None]) + bottom * fy[:, None]
            present = original[original != 0]
            matte = int(np.median(present)) if present.size else 0
            color = np.repeat(np.repeat(np.where(original == 0, matte, original), 2, axis=0), 2, axis=1).astype(np.uint8)
            fallback += 1
        else:
            intensity = img.astype(np.float32)
            if agree >= .5: intensity = 255 - intensity
            opacity = np.clip((intensity - 48) / 159, 0, 1)
            matte = 0 if agree >= .5 else 255
            opaque_color = np.minimum(((img.astype(np.uint16) + 8) // 16) * 16, 255).astype(np.uint8)
            color = np.where(opacity < .999, matte, opaque_color).astype(np.uint8)
        alpha = (np.round(opacity * 15).astype(np.uint8) * 17).astype(np.uint8)
        result = color.astype(np.uint16) | (alpha.astype(np.uint16) << 8)
        encoded = encode(result.ravel())
        f.write(struct.pack('<i', len(encoded))); f.write(encoded)
        frames += 1
        if frames % 1000 == 0: print(frames, 'fallback', fallback, flush=True)
    f.seek(12); f.write(struct.pack('<i', frames))
if proc.wait() != 0 or not frames: raise RuntimeError('ffmpeg failed')
print('frames', frames, 'fallback', fallback)
