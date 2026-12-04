#!/usr/bin/env python3
"""make-icon.py - turn the game's icon PNG into the multi-size .ico the window embeds.

source of truth is assets\\custom\\app_icon.png.  build.ps1 runs this script and compiles
the result into build\\tubular.exe (src\\recomp\\tubular.rc, llvm-rc), so the executable,
its title bar, the taskbar entry and Alt-Tab all show the icon.

The PNG is read directly (8-bit, non-interlaced, grey/RGB/RGBA), resampled with a box
filter - premultiplied by alpha, so no dark fringe creeps into a transparent edge - to
the sizes Windows asks for, and written as a multi-size ICO.  Icons of 64 pixels and
below are stored as 32-bit BMP entries (what every Windows version understands, the
16-pixel title bar icon included); 96 pixels and up as PNG entries, which Vista and
later read.

usage: make-icon.py <in.png> <out.ico>
"""
import struct
import sys
import zlib

# The sizes Windows picks from: 16/20/24 for the title bar and small views at 100/125/150%
# scaling, 32/40/48 for the taskbar and medium views, then the large ones for Explorer and
# Alt-Tab.
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
PNG_FROM = 96          # this size and up are stored as PNG-compressed entries


def read_png(path):
    data = open(path, 'rb').read()
    if data[:8] != b'\x89PNG\r\n\x1a\n':
        raise SystemExit('%s is not a PNG' % path)
    pos = 8
    idat = bytearray()
    width = height = depth = colour = interlace = None
    while pos < len(data):
        length = struct.unpack('>I', data[pos:pos + 4])[0]
        kind = data[pos + 4:pos + 8]
        chunk = data[pos + 8:pos + 8 + length]
        if kind == b'IHDR':
            width, height, depth, colour, comp, filt, interlace = \
                struct.unpack('>IIBBBBB', chunk)
        elif kind == b'IDAT':
            idat += chunk
        elif kind == b'IEND':
            break
        pos += 12 + length
    if depth != 8 or colour not in (0, 2, 4, 6) or interlace != 0:
        raise SystemExit('%s: only 8-bit, non-interlaced grey/RGB/RGBA PNGs are supported'
                         ' (depth %s, colour type %s, interlace %s)'
                         % (path, depth, colour, interlace))
    channels = {0: 1, 2: 3, 4: 2, 6: 4}[colour]
    raw = zlib.decompress(bytes(idat))
    stride = width * channels
    rows = []
    prev = bytearray(stride)
    off = 0
    for _ in range(height):
        kind = raw[off]
        off += 1
        line = bytearray(raw[off:off + stride])
        off += stride
        if kind == 1:
            for i in range(channels, stride):
                line[i] = (line[i] + line[i - channels]) & 255
        elif kind == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 255
        elif kind == 3:
            for i in range(stride):
                a = line[i - channels] if i >= channels else 0
                line[i] = (line[i] + ((a + prev[i]) >> 1)) & 255
        elif kind == 4:
            for i in range(stride):
                a = line[i - channels] if i >= channels else 0
                b = prev[i]
                c = prev[i - channels] if i >= channels else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                near = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                line[i] = (line[i] + near) & 255
        elif kind != 0:
            raise SystemExit('%s: bad PNG filter type %d' % (path, kind))
        prev = line
        rows.append(bytes(line))
    # one tuple per pixel, already premultiplied by its alpha
    out = []
    for y in range(height):
        line = rows[y]
        row = bytearray(width * 4)
        for x in range(width):
            o = x * channels
            if channels == 4:
                r, g, b, a = line[o], line[o + 1], line[o + 2], line[o + 3]
            elif channels == 3:
                r, g, b, a = line[o], line[o + 1], line[o + 2], 255
            elif channels == 2:
                r = g = b = line[o]
                a = line[o + 1]
            else:
                r = g = b = line[o]
                a = 255
            row[x * 4 + 0] = (r * a + 127) // 255
            row[x * 4 + 1] = (g * a + 127) // 255
            row[x * 4 + 2] = (b * a + 127) // 255
            row[x * 4 + 3] = a
        out.append(row)
    return width, height, out


def box_weights(src_len, dst_len):
    """For every destination pixel, the source pixels it covers and their shares."""
    out = []
    scale = float(src_len) / float(dst_len)
    for i in range(dst_len):
        a = i * scale
        b = (i + 1) * scale
        shares = []
        j = int(a)
        while j < b:
            overlap = min(b, j + 1.0) - max(a, float(j))
            if overlap > 0.0:
                shares.append((j, overlap / scale))
            j += 1
        out.append(shares)
    return out


def resample(rows, sw, sh, dw, dh):
    """Area-average downscale of a premultiplied RGBA image (separable, two passes)."""
    hor = []
    for y in range(sh):
        src = rows[y]
        dst = bytearray(dw * 4)
        for x, shares in enumerate(box_weights(sw, dw)):
            r = g = b = a = 0.0
            o = x * 4
            for sx, w in shares:
                p = sx * 4
                r += src[p] * w
                g += src[p + 1] * w
                b += src[p + 2] * w
                a += src[p + 3] * w
            dst[o] = min(255, int(r + 0.5))
            dst[o + 1] = min(255, int(g + 0.5))
            dst[o + 2] = min(255, int(b + 0.5))
            dst[o + 3] = min(255, int(a + 0.5))
        hor.append(dst)
    ver = []
    for y, shares in enumerate(box_weights(sh, dh)):
        dst = bytearray(dw * 4)
        for x in range(dw):
            r = g = b = a = 0.0
            o = x * 4
            for sy, w in shares:
                p = hor[sy][o:o + 4]
                r += p[0] * w
                g += p[1] * w
                b += p[2] * w
                a += p[3] * w
            dst[o] = min(255, int(r + 0.5))
            dst[o + 1] = min(255, int(g + 0.5))
            dst[o + 2] = min(255, int(b + 0.5))
            dst[o + 3] = min(255, int(a + 0.5))
        ver.append(dst)
    # back to straight alpha, which is what both entry formats store
    out = []
    for row in ver:
        line = bytearray(row)
        for x in range(dw):
            o = x * 4
            a = line[o + 3]
            if 0 < a < 255:
                for c in range(3):
                    line[o + c] = min(255, (line[o + c] * 255 + a // 2) // a)
        out.append(line)
    return out


def png_entry(rows, size):
    raw = b''.join(b'\x00' + bytes(rows[y]) for y in range(size))

    def chunk(kind, payload):
        return (struct.pack('>I', len(payload)) + kind + payload +
                struct.pack('>I', zlib.crc32(kind + payload) & 0xffffffff))

    ihdr = struct.pack('>IIBBBBB', size, size, 8, 6, 0, 0, 0)
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', ihdr) +
            chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))


def bmp_entry(rows, size):
    header = struct.pack('<IiiHHIIiiII', 40, size, 2 * size, 1, 32, 0,
                         size * size * 4, 0, 0, 0, 0)
    xor = bytearray()
    for y in range(size - 1, -1, -1):             # bottom row first
        line = rows[y]
        for x in range(size):
            o = x * 4
            xor += bytes((line[o + 2], line[o + 1], line[o], line[o + 3]))
    mask_stride = ((size + 31) // 32) * 4
    mask = bytearray()
    for y in range(size - 1, -1, -1):
        line = rows[y]
        bits = bytearray(mask_stride)
        for x in range(size):
            if line[x * 4 + 3] == 0:
                bits[x >> 3] |= 0x80 >> (x & 7)
        mask += bits
    return header + bytes(xor) + bytes(mask)


def main():
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    src, dst = sys.argv[1], sys.argv[2]
    width, height, rows = read_png(src)
    entries = []
    for size in SIZES:
        if size > max(width, height):
            continue
        image = resample(rows, width, height, size, size)
        data = png_entry(image, size) if size >= PNG_FROM else bmp_entry(image, size)
        entries.append((size, data))
    if not entries:
        raise SystemExit('%s is smaller than 16 pixels' % src)
    out = bytearray(struct.pack('<HHH', 0, 1, len(entries)))
    offset = 6 + 16 * len(entries)
    for size, data in entries:
        out += struct.pack('<BBBBHHII', 0 if size >= 256 else size,
                           0 if size >= 256 else size, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    for _, data in entries:
        out += data
    with open(dst, 'wb') as f:
        f.write(out)
    print('icon: %s -> %s (%s, %d bytes)' %
          (src, dst, ' '.join(str(s) for s, _ in entries), len(out)))


if __name__ == '__main__':
    main()
