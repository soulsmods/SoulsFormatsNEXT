using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace SoulsFormats
{
    /// <summary>
    /// Companion file to a FLVER that maps vertices outside faceset FSFlags.None to vertices within it.
    /// I suppose it's used to avoid creating a separate LOD system on the Havok side.
    /// </summary>
    public class CLM2 : SoulsFile<CLM2>
    {
        /// <summary>
        /// Each of these corresponds to a mesh in the FLVER.
        /// </summary>
        public List<Mesh> Meshes { get; set; }

        /// <summary>
        /// Creates a new CLM2 with no meshes.
        /// </summary>
        public CLM2()
        {
            Meshes = new List<Mesh>();
        }

        /// <summary>
        /// Checks whether the data appears to be a file of this format.
        /// </summary>
        protected override bool Is(BinaryReaderEx br)
        {
            if (br.Length < 4)
                return false;

            string magic = br.GetASCII(0, 4);
            return magic == "CLM2";
        }

        /// <summary>
        /// Deserializes file data from a stream.
        /// </summary>
        protected override void Read(BinaryReaderEx br)
        {
            br.AssertASCII("CLM2");
            br.AssertInt32(0);
            br.AssertInt16(1);
            br.AssertInt16(1);
            br.AssertInt32(0);
            br.AssertInt32(0);
            int meshCount = br.ReadInt32();
            br.AssertInt32(0x28);
            br.AssertInt32(0);
            br.AssertInt32(0);
            br.AssertInt32(0x28);

            Meshes = new List<Mesh>(meshCount);
            for (int i = 0; i < meshCount; i++)
                Meshes.Add(new Mesh(br));
        }

        /// <summary>
        /// Serializes file data to a stream.
        /// </summary>
        protected override void Write(BinaryWriterEx bw)
        {
            bw.WriteASCII("CLM2");
            bw.WriteInt32(0);
            bw.WriteInt16(1);
            bw.WriteInt16(1);
            bw.WriteInt32(0);
            bw.WriteInt32(0);
            bw.WriteInt32(Meshes.Count);
            bw.WriteInt32(0x28);
            bw.WriteInt32(0);
            bw.WriteInt32(0);
            bw.WriteInt32(0x28);

            for (int i = 0; i < Meshes.Count; i++)
                Meshes[i].WriteHeader(bw, i);

            for (int i = 0; i < Meshes.Count; i++)
                Meshes[i].WriteEntries(bw, i);
        }

        /// <summary>
        /// Fills CLM2 with meshes and their entries from given FLVER.
        /// </summary>
        protected void Fill(FLVER2 flver)
        {
            // BB/DS3 are earliest appearing FLVER version with CLM2.
            if (flver.Header.Version < 0x20013)
            {
                throw new InvalidDataException($"FLVER version 0x{flver.Header.Version:X} has no CLM2.");
            }

            Meshes = new List<Mesh>();
            List<FLVER2.Mesh> meshes = flver.Meshes;
            for (int i = 0; i < meshes.Count; i++)
            {
                List<Mesh.Entry> entries = new List<Mesh.Entry>();
                FLVER2.Mesh mesh = meshes[i];
                List<FLVER.Vertex> vertices = mesh.Vertices;

                // only cloth meshes have entries in clm2
                if (!flver.Materials[mesh.MaterialIndex].MTD.ToLowerInvariant().Contains("_cloth") || vertices.Count == 0)
                {
                    Meshes.Add(new Mesh(entries));
                    continue;
                }
                // bunch of checks
                if (vertices.Count > short.MaxValue + 1)
                {
                    throw new InvalidDataException($"Cloth mesh {i} has more than 32768 vertices. CLM2 indices are 16 bit.");
                }
                if (mesh.FaceSets.Count == 0)
                {
                    throw new InvalidDataException($"Cloth mesh {i} has no face sets.");
                }

                // find faceset FSFlags.None and other facesets
                FLVER2.FaceSet LOD0FaceSet = null;
                List<FLVER2.FaceSet> nonLod0FaceSet = new List<FLVER2.FaceSet>();
                foreach (FLVER2.FaceSet faceSet in mesh.FaceSets)
                {
                    if (faceSet.Flags == FLVER2.FaceSet.FSFlags.None)
                    {
                        LOD0FaceSet = faceSet;
                        continue;
                    }
                    nonLod0FaceSet.Add(faceSet);
                }
                if (LOD0FaceSet == null)
                {
                    LOD0FaceSet = mesh.FaceSets[0];
                    nonLod0FaceSet.RemoveAt(0);
                }

                // get indices of faceset FSFlags.None and indices that aren't in it
                HashSet<int> Lod0Indices = new HashSet<int>();
                HashSet<int> NonLod0Indices = new HashSet<int>();
                foreach (int index in LOD0FaceSet.Indices)
                {
                    Lod0Indices.Add(index);
                }
                foreach (FLVER2.FaceSet faceSet in nonLod0FaceSet)
                {
                    foreach (int index in faceSet.Indices)
                    {
                        if (!Lod0Indices.Contains(index))
                            NonLod0Indices.Add(index);
                    }
                }
                List<int> Lod0Sorted = new List<int>(Lod0Indices);
                List<int> NonLod0Sorted = new List<int>(NonLod0Indices);
                Lod0Sorted.Sort();
                NonLod0Sorted.Sort();

                Dictionary<Vector3, int> lod0ByPosition = new Dictionary<Vector3, int>();
                foreach (int index in Lod0Sorted)
                {
                    lod0ByPosition.TryAdd(vertices[index].Position, index);
                }

                // first check exact position match in faceset FSFlags.None (happenns most of the time), fallback to closest vertex.
                foreach (int index in NonLod0Sorted)
                {
                    Vector3 position = vertices[index].Position;

                    int lod0Index;
                    if (lod0ByPosition.ContainsKey(position))
                    {
                        lod0Index = lod0ByPosition[position];
                    }
                    else
                    {
                        lod0Index = FindClosest(vertices, Lod0Sorted, position);
                    }

                    Mesh.Entry entry = new Mesh.Entry((short)lod0Index, (short)index);
                    entries.Add(entry);
                }

                // apparently sorted in actual files
                entries.Sort(CompareEntries);
                Meshes.Add(new Mesh(entries));
            }
        }

        private static int FindClosest(List<FLVER.Vertex> vertices, List<int> lod0Sorted, Vector3 position)
        {
            int closestIndex = -1;
            float closestDistance = float.MaxValue;

            foreach (int index in lod0Sorted)
            {
                float distance = Vector3.DistanceSquared(position, vertices[index].Position);
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closestIndex = index;
                }
            }

            return closestIndex;
        }

        private static int CompareEntries(Mesh.Entry a, Mesh.Entry b)
        {
            if (a.lod0Index != b.lod0Index)
            {
                return a.lod0Index.CompareTo(b.lod0Index);
            }

            return a.nonLod0Index.CompareTo(b.nonLod0Index);
        }

        /// <summary>
        /// A corresponding to FLVER per mesh list of vertex index pairs used to bind vertices outside faceset FSFlags.None to vertices within it for Havok cloth simulated meshes. Empty for not simulated meshes.
        /// </summary>
        public partial class Mesh : List<Mesh.Entry>
        {
            internal Mesh(BinaryReaderEx br) : base()
            {
                br.AssertInt32(0);
                int entryCount = br.ReadInt32();
                uint entriesOffset = br.ReadUInt32();
                br.AssertInt32(0);

                br.StepIn(entriesOffset);
                {
                    for (int i = 0; i < entryCount; i++)
                        Add(new Entry(br));
                }
                br.StepOut();
            }

            internal Mesh(List<Mesh.Entry> entries) : base(entries) { }

            internal void WriteHeader(BinaryWriterEx bw, int index)
            {
                bw.WriteInt32(0);
                bw.WriteInt32(Count);
                bw.ReserveUInt32($"EntriesOffset{index}");
                bw.WriteInt32(0);
            }

            internal void WriteEntries(BinaryWriterEx bw, int index)
            {
                if (Count == 0)
                {
                    bw.FillUInt32($"EntriesOffset{index}", 0);
                }
                else
                {
                    bw.FillUInt32($"EntriesOffset{index}", (uint)bw.Position);
                    foreach (Entry entry in this)
                        entry.Write(bw);
                    bw.Pad(8);
                }
            }
            /// <summary>
            /// Maps a vertex outside faceset FSFlags.None to a vertex within it.
            /// </summary>
            public class Entry
            {
                /// <summary>
                /// Index to vertex in faceset FSFlags.None
                /// </summary>
                public short lod0Index { get; set; }

                /// <summary>
                /// Index to vertex not included in faceset FSFlags.None vertices.
                /// </summary>
                public short nonLod0Index { get; set; }

                /// <summary>
                /// Creates a new Entry with the given values.
                /// </summary>
                public Entry(short lod0_index, short outer_index)
                {
                    lod0Index = lod0_index;
                    nonLod0Index = outer_index;
                }

                internal Entry(BinaryReaderEx br)
                {
                    lod0Index = br.ReadInt16();
                    nonLod0Index = br.ReadInt16();
                }

                internal void Write(BinaryWriterEx bw)
                {
                    bw.WriteInt16(lod0Index);
                    bw.WriteInt16(nonLod0Index);
                }

                /// <summary>
                /// Returns the two member values as a string.
                /// </summary>
                public override string ToString()
                {
                    return $"{lod0Index} - {nonLod0Index}";
                }
            }
        }
    }
}