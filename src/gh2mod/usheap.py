"""Minimal PE / .NET metadata reader for the #US (user strings) heap.

The game keeps a number of UI labels as string literals compiled into the assembly. Those live in
the #US heap as UTF-16 blobs with a variable-length length prefix. Because every entry is
length-prefixed, a replacement must have exactly the same number of UTF-16 code units; shorter
Chinese is padded with spaces by the data file. Rewriting in place therefore keeps the whole file
byte-for-byte the same size and cannot disturb anything else in the assembly.
"""
import io
import struct


def _rva_to_off(sections, rva):
    for va, vs, raw, rawsz in sections:
        if va <= rva < va + max(vs, rawsz):
            return raw + (rva - va)
    raise ValueError("rva out of range: %#x" % rva)


def parse_us(path):
    """Return (whole file bytes, offset of the #US heap, heap size, entries).

    entries: list of (blob_start, data_start, blob_length, text)
    """
    with io.open(path, "rb") as f:
        d = f.read()
    pe = struct.unpack_from("<I", d, 0x3C)[0]
    if d[pe:pe + 4] != b"PE\0\0":
        raise ValueError("not a PE file")
    nsec = struct.unpack_from("<H", d, pe + 6)[0]
    optsz = struct.unpack_from("<H", d, pe + 20)[0]
    opt = pe + 24
    magic = struct.unpack_from("<H", d, opt)[0]
    ddir = opt + (96 if magic == 0x10B else 112)
    clr_rva, clr_sz = struct.unpack_from("<II", d, ddir + 14 * 8)
    sec = opt + optsz
    sections = []
    for i in range(nsec):
        off = sec + i * 40
        vs, va, rawsz, raw = struct.unpack_from("<IIII", d, off + 8)
        sections.append((va, vs, raw, rawsz))
    clr = _rva_to_off(sections, clr_rva)
    md_rva, md_sz = struct.unpack_from("<II", d, clr + 8)
    md = _rva_to_off(sections, md_rva)
    if d[md:md + 4] != b"BSJB":
        raise ValueError("no metadata signature - is this a managed assembly?")
    verlen = struct.unpack_from("<I", d, md + 12)[0]
    p = md + 16 + verlen
    _flags, nstreams = struct.unpack_from("<HH", d, p)
    p += 4
    streams = {}
    for _i in range(nstreams):
        so, ss = struct.unpack_from("<II", d, p)
        p += 8
        e = d.index(b"\0", p)
        streams[d[p:e].decode()] = (so, ss)
        p = (e + 4) & ~3
    if "#US" not in streams:
        raise ValueError("assembly has no #US heap")
    usso, ussz = streams["#US"]
    us = md + usso
    entries = []
    pos = 0
    while pos < ussz:
        start = pos
        b = d[us + pos]
        if b & 0x80 == 0:
            ln = b
            pos += 1
        elif b & 0xC0 == 0x80:
            ln = ((b & 0x3F) << 8) | d[us + pos + 1]
            pos += 2
        else:
            ln = ((b & 0x1F) << 24) | (d[us + pos + 1] << 16) | (d[us + pos + 2] << 8) | d[us + pos + 3]
            pos += 4
        if ln == 0:
            pos = start + 1
            continue
        blob = d[us + pos:us + pos + ln]
        pos += ln
        raw = blob[:-1] if ln % 2 == 1 else blob
        try:
            text = raw.decode("utf-16-le")
        except Exception:
            text = ""
        entries.append((start, pos - ln, ln, text))
    return d, us, ussz, entries


def replace_literal(path, src, dst):
    """Rewrite every #US entry whose text equals `src` to `dst`. Returns the number written."""
    if len(src) != len(dst):
        raise ValueError("length must match: %r (%d) vs %r (%d)" % (src, len(src), dst, len(dst)))
    data, us, _ussz, entries = parse_us(path)
    hits = [e for e in entries if e[3] == src]
    if not hits:
        return 0
    buf = bytearray(data)
    enc_src = src.encode("utf-16-le")
    enc_dst = dst.encode("utf-16-le")
    for e in hits:
        off = us + e[1]
        if bytes(buf[off:off + len(src) * 2]) != enc_src:
            raise AssertionError("heap contents moved under us at %d" % off)
        buf[off:off + len(src) * 2] = enc_dst
    if len(buf) != len(data):
        raise AssertionError("size changed")
    tmp = path + ".gh2mod-tmp"
    with io.open(tmp, "wb") as f:
        f.write(bytes(buf))
    io.open(tmp, "rb").close()
    os_replace(tmp, path)
    return len(hits)


def os_replace(a, b):
    import os
    os.replace(a, b)
