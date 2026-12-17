using System;
using System.IO;

namespace Undertow.Content
{
    // Reconstitute the PNG for Unity's normal LoadImage path. Only the DEFLATE
    // representation changes. The original IHDR, scanlines and Adler-32 survive.
    internal static class StoreAtlas
    {
        private static readonly uint[] Crc = CrcTable();

        private static uint[] CrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; ++i)
            {
                uint n = i;
                for (int j = 0; j < 8; j++) n = (n >> 1) ^ ((n & 1) != 0 ? 0xedb88320u : 0u);
                table[i] = n;
            }
            return table;
        }

        internal static Stream Decode(Stream stream)
        {
            using (var r = new BinaryReader(stream))
            {
                if (r.ReadInt32() != 0x31505455) throw new InvalidDataException("Unknown store atlas encoding");
                byte[] header = r.ReadBytes(33), adler = r.ReadBytes(4);
                int w = header[18] * 256 + header[19], h = header[22] * 256 + header[23];
                if (w < 1 || h < 1 || w > 4096 || h > 4096 || (w*h)%2 != 0) throw new InvalidDataException("Invalid atlas dimensions");
                var colors = new int[r.ReadUInt16()];
                for (int i = 0; i < colors.Length; i++) colors[i] = r.ReadInt32();
                var next = new ushort[colors.Length * 16];
                for (int i = 0; i < colors.Length; i++)
                {
                    int n = r.ReadByte();
                    if (n > 15) throw new InvalidDataException("Invalid atlas table");
                    for (int j = 0; j < n; ++j) next[16*i+j] = r.ReadUInt16();
                }
                byte[] codes = r.ReadBytes(w*h/2);
                // Store a whole number of rows per DEFLATE block. No second
                // full-sized pixel array or runtime recompression is needed.
                int stride = w*4 + 1, rows = 65535 / stride;
                int length = 6 + stride*h + 5*((h+rows-1)/rows);
                var png = new MemoryStream(length + 57);
                png.Write(header,0,33);
                var writer = new BinaryWriter(png);
                writer.Write(System.Net.IPAddress.HostToNetworkOrder(length));
                writer.Write(0x54414449); // IDAT
                writer.Write((ushort)0x0178);
                int last = 0, p = 0;
                var line = new int[w];
                var bytes = new byte[stride];
                for (int y = 0; y < h; y++)
                {
                    if (y % rows == 0)
                    {
                        ushort size = (ushort)(stride * Math.Min(rows,h-y));
                        writer.Write((byte)(y+rows >= h ? 1 : 0));
                        writer.Write(size);
                        writer.Write((ushort)~size);
                    }
                    for (int x = 0; x < w; x++,p++)
                    {
                        int rank = (codes[p>>1] >> ((p&1)*4)) & 15;
                        last = rank == 15 ? r.ReadUInt16() : next[16*last+rank];
                        line[x] = colors[last];
                    }
                    Buffer.BlockCopy(line,0,bytes,1,4*w);
                    writer.Write(bytes);
                }
                if (stream.ReadByte() != -1) throw new InvalidDataException("Trailing atlas data");
                writer.Write(adler);
                byte[] buffer = png.GetBuffer();
                uint crc = uint.MaxValue;
                for (int i = 37; i < 41 + length; i++) crc = (crc >> 8) ^ Crc[(crc ^ buffer[i]) & 255];
                writer.Write(System.Net.IPAddress.HostToNetworkOrder((int)~crc));
                writer.Write(new byte[] {0,0,0,0,73,69,78,68,174,66,96,130});
                png.Position = 0;
                return png;
            }
        }
    }
}
