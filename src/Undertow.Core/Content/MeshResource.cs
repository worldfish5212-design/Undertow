using System.IO;
using System.IO.Compression;

namespace Undertow.Content
{
    internal static class MeshResource
    {
        // Manifest streams are seekable. Preserve Length for the existing binary
        // atlas readers and byte-for-byte comparisons in the offline suites.
        internal static Stream Open(string name)
        {
            Stream source = typeof(MeshResource).Assembly.GetManifestResourceStream(name);
            if (source == null) return null;
            try
            {
                if (!IsGzip(source)) return source;
                using (source)
                using (var gzip = new GZipStream(source, CompressionMode.Decompress))
                {
                    if (name.StartsWith("Undertow.StoreArt.", System.StringComparison.Ordinal))
                        return StoreAtlas.Decode(gzip);
                    var result = new MemoryStream();
                    gzip.CopyTo(result);
                    result.Position = 0;
                    return result;
                }
            }
            catch { source.Dispose(); throw; }
        }

        internal static bool IsGzip(Stream stream)
        {
            long start = stream.Position;
            bool compressed = stream.ReadByte() == 0x1f && stream.ReadByte() == 0x8b;
            stream.Position = start;
            return compressed;
        }
    }
}
