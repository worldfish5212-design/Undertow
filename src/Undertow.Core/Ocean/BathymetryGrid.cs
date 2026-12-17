using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Undertow.Ocean
{
    /// <summary>
    /// Water depth on a regular grid over a whole map (design document 4.1 / 18.3: 250 m cells). Coordinates are the
    /// game's global x / z (map centre = 0, 0); depths are metres of water, 0 = land.
    /// </summary>
    public class BathymetryGrid
    {
        private const uint Magic = 0x47425455;   // "UTBG"
        private const int FormatVersion = 2;

        public string Map = "";
        /// <summary>Changes when the map's terrain does: a cached grid with another signature is rebuilt.</summary>
        public string Signature = "";
        public float Cell = 250f;
        public int Nx, Nz;
        /// <summary>Global x / z of node (0, 0).</summary>
        public float MinX, MinZ;
        /// <summary>Row by row along x; index = iz * Nx + ix.</summary>
        public float[] Depth = new float[0];

        // ---- what the grid was built from (for logs and the debug overlay)
        public int LandNodes, ColliderNodes, TextureNodes, DefaultNodes;
        public float Deepest;

        public BathymetryGrid()
        {
        }

        public BathymetryGrid(string map, string signature, float sizeX, float sizeZ, float cell)
        {
            Map = map;
            Signature = signature;
            Cell = cell;
            Nx = Mathf.Max(2, Mathf.RoundToInt(sizeX / cell) + 1);
            Nz = Mathf.Max(2, Mathf.RoundToInt(sizeZ / cell) + 1);
            MinX = -0.5f * (Nx - 1) * cell;
            MinZ = -0.5f * (Nz - 1) * cell;
            Depth = new float[Nx * Nz];
        }

        public float NodeX(int ix)
        {
            return MinX + ix * Cell;
        }

        public float NodeZ(int iz)
        {
            return MinZ + iz * Cell;
        }

        /// <summary>Water depth at a global position, metres; bilinear between nodes, the edge value outside the map.</summary>
        public float Sample(float globalX, float globalZ)
        {
            if (Depth.Length == 0) return 0f;
            float fx = Mathf.Clamp((globalX - MinX) / Cell, 0f, Nx - 1.001f);
            float fz = Mathf.Clamp((globalZ - MinZ) / Cell, 0f, Nz - 1.001f);
            int ix = (int)fx, iz = (int)fz;
            float tx = fx - ix, tz = fz - iz;
            int i = iz * Nx + ix;
            float a = Depth[i], b = Depth[i + 1], c = Depth[i + Nx], d = Depth[i + Nx + 1];
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), tz);
        }

        /// <summary>The shallowest of the four nodes around a position: what a keel has to clear.</summary>
        public float SampleShallowest(float globalX, float globalZ)
        {
            if (Depth.Length == 0) return 0f;
            int ix = (int)Mathf.Clamp((globalX - MinX) / Cell, 0f, Nx - 1.001f);
            int iz = (int)Mathf.Clamp((globalZ - MinZ) / Cell, 0f, Nz - 1.001f);
            int i = iz * Nx + ix;
            return Mathf.Min(Mathf.Min(Depth[i], Depth[i + 1]), Mathf.Min(Depth[i + Nx], Depth[i + Nx + 1]));
        }

        private bool ValidGeometry()
        {
            return Cell > 0f && !float.IsNaN(Cell) && !float.IsInfinity(Cell) &&
                Nx >= 2 && Nz >= 2 && (long)Nx * Nz <= 4000000L && Finite(MinX) && Finite(MinZ);
        }

        private static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }

        // Walk the cells centred on measured nodes. Even a short diagonal crossing of a
        // single land cell can fall between regular samples of the interpolated depth.
        internal bool CrossesLand(double x0,double z0,double x1,double z1)
        {
            if (!ValidGeometry() || Depth==null || Depth.Length!=Nx*Nz ||
                !Finite(x0) || !Finite(z0) || !Finite(x1) || !Finite(z1)) return true;
            double x=(x0-MinX)/Cell+.5, z=(z0-MinZ)/Cell+.5;
            double dx=(x1-x0)/Cell, dz=(z1-z0)/Cell;
            if (!Finite(dx) || !Finite(dz) || !Finite(x) || !Finite(z)) return true;
            int ix=(int)Math.Max(0,Math.Min(Nx-1,Math.Floor(x)));
            int iz=(int)Math.Max(0,Math.Min(Nz-1,Math.Floor(z)));
            int sx=Math.Sign(dx), sz=Math.Sign(dz);
            double stepX=sx==0 ? double.PositiveInfinity : 1/Math.Abs(dx);
            double stepZ=sz==0 ? double.PositiveInfinity : 1/Math.Abs(dz);
            double nextX=sx==0 ? stepX : (ix+(sx>0 ? 1 : 0)-x)/dx;
            double nextZ=sz==0 ? stepZ : (iz+(sz>0 ? 1 : 0)-z)/dz;
            for (int step=0; step<Nx+Nz+4; step++)
            {
                if (Depth[iz*Nx+ix]<=0f) return true;
                if ((sx>0 && ix==Nx-1) || (sx<0 && ix==0)) nextX=double.PositiveInfinity;
                if ((sz>0 && iz==Nz-1) || (sz<0 && iz==0)) nextZ=double.PositiveInfinity;
                double next=Math.Min(nextX,nextZ);
                if (next>1) return false;
                if (nextX==next) { ix+=sx; nextX+=stepX; }
                if (nextZ==next) { iz+=sz; nextZ+=stepZ; }
            }
            return true;
        }

        public void Recount()
        {
            Deepest = 0f;
            for (int i = 0; i < Depth.Length; i++)
                if (Depth[i] > Deepest) Deepest = Depth[i];
        }

        // ---------------------------------------------------------------- cache file

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            using (BinaryWriter w = new BinaryWriter(File.Open(tmp, FileMode.Create, FileAccess.Write), Encoding.UTF8))
            {
                w.Write(Magic);
                w.Write(FormatVersion);
                w.Write(Map);
                w.Write(Signature);
                w.Write(Cell);
                w.Write(Nx);
                w.Write(Nz);
                w.Write(MinX);
                w.Write(MinZ);
                w.Write(LandNodes);
                w.Write(ColliderNodes);
                w.Write(TextureNodes);
                w.Write(DefaultNodes);
                // decimetres in 16 bits: 0 .. 6553 m
                for (int i = 0; i < Depth.Length; i++)
                    w.Write((ushort)Mathf.Clamp(Mathf.RoundToInt(Depth[i] * 10f), 0, 65535));
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Null when the file is missing, damaged, or was written for another map or terrain.</summary>
        public static BathymetryGrid Load(string path, string map, string signature)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (BinaryReader r = new BinaryReader(File.OpenRead(path), Encoding.UTF8))
                {
                    if (r.ReadUInt32() != Magic || r.ReadInt32() != FormatVersion) return null;
                    BathymetryGrid g = new BathymetryGrid();
                    g.Map = r.ReadString();
                    g.Signature = r.ReadString();
                    if (g.Map != map || g.Signature != signature) return null;
                    g.Cell = r.ReadSingle();
                    g.Nx = r.ReadInt32();
                    g.Nz = r.ReadInt32();
                    g.MinX = r.ReadSingle();
                    g.MinZ = r.ReadSingle();
                    g.LandNodes = r.ReadInt32();
                    g.ColliderNodes = r.ReadInt32();
                    g.TextureNodes = r.ReadInt32();
                    g.DefaultNodes = r.ReadInt32();
                    if (!g.ValidGeometry() || r.BaseStream.Length-r.BaseStream.Position != 2L*g.Nx*g.Nz) return null;
                    g.Depth = new float[g.Nx * g.Nz];
                    for (int i = 0; i < g.Depth.Length; i++) g.Depth[i] = r.ReadUInt16() * 0.1f;
                    g.Recount();
                    return g;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
