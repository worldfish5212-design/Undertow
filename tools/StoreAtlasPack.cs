// Build-only lossless packaging of the single-IDAT, filter-0 RGBA8 store atlases.
// The dictionary contains the original 32-bit colours. No palette quantization.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

public static class StoreAtlasPack
{
    public static bool TryPack(string path, string target)
    {
        byte[] png = File.ReadAllBytes(path);
        // Leave other PNG encodings byte-for-byte intact.
        if (png.Length < 64 || BitConverter.ToUInt32(png, 0) != 0x474e5089 ||
            png[24] != 8 || png[25] != 6 || png[28] != 0 ||
            BitConverter.ToUInt32(png, 37) != 0x54414449 ||
            System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(png, 33)) != png.Length - 57) return false;
        int width = png[18] * 256 + png[19], height = png[22] * 256 + png[23];
        if (png[16] + png[17] + png[20] + png[21] != 0 || width < 1 || height < 1 ||
            width > 4096 || height > 4096 || (width * height) % 2 != 0) return false;
        int stride = 4 * width + 1;
        byte[] raw;
        using (var source = new MemoryStream(png, 43, png.Length - 63))
        using (var inflater = new DeflateStream(source, CompressionMode.Decompress))
        using (var buf = new MemoryStream())
        {
            inflater.CopyTo(buf);
            raw = buf.ToArray();
        }
        if (raw.Length != height * stride) return false;
        var palette = new Dictionary<int, ushort>();
        var colors = new List<int>();
        var next = new List<Dictionary<ushort, int>>();
        var pixels = new ushort[width * height];
        ushort last = 0;
        int p = 0;
        for (int row = 0; row < raw.Length; row += stride)
        {
            if (raw[row] != 0) return false;
            for (int pos = row + 1; pos < row + stride; pos += 4)
            {
                int color = BitConverter.ToInt32(raw, pos);
                ushort code;
                if (!palette.TryGetValue(color, out code))
                {
                    if (colors.Count == ushort.MaxValue) return false;
                    code = (ushort)colors.Count;
                    palette.Add(color, code);
                    colors.Add(color);
                    next.Add(new Dictionary<ushort, int>());
                }
                int n;
                next[last].TryGetValue(code, out n);
                next[last][code] = n + 1;
                pixels[p++] = last = code;
            }
        }

        using (var file = File.Create(target))
        using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
        using (var writer = new BinaryWriter(gzip))
        {
            writer.Write(0x31505455); // UTP1
            writer.Write(png, 0, 33); // PNG signature and IHDR
            writer.Write(png, png.Length - 20, 4); // original Adler-32 of all scanlines
            writer.Write((ushort)colors.Count);
            foreach (int rgba in colors) writer.Write(rgba);
            foreach (var table in next)
            {
                var frequent = table.OrderByDescending(x => x.Value).ThenBy(x => x.Key).Take(15).Select(x => x.Key).ToArray();
                table.Clear();
                writer.Write((byte)frequent.Length);
                foreach (ushort key in frequent)
                {
                    table.Add(key, table.Count);
                    writer.Write(key);
                }
            }
            // One nibble per pixel. 15 escapes to a literal dictionary index.
            byte[] ranks = new byte[pixels.Length / 2];
            using (var extra = new MemoryStream())
            {
                last = 0;
                for (int i = 0; i < pixels.Length; ++i)
                {
                    ushort code = pixels[i];
                    int rank;
                    if (!next[last].TryGetValue(code, out rank))
                    {
                        rank = 15;
                        extra.WriteByte((byte)code);
                        extra.WriteByte((byte)(code >> 8));
                    }
                    ranks[i >> 1] |= (byte)(rank << ((i & 1) * 4));
                    last = code;
                }
                writer.Write(ranks);
                extra.WriteTo(gzip);
            }
        }
        return new FileInfo(target).Length < png.Length;
    }
}
