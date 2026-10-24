using System;
using System.Collections.Generic;

// The room graph deliberately has no Unity or mutable-global-RNG dependency. A saved
// seed and a chunk address always recreate the same passages, regardless of visit order.
internal static class BackroomsTopology
{
    // These are navigation sectors, not architectural rooms. Several sectors may
    // form one room with a concave outline; the addresses remain save-compatible.
    internal const int RoomsPerChunk = 4;
    internal const int CurrentLayoutVersion = 2;
    internal const float WallShoulderFraction = 0.22f;
    internal const float MaximumWallOffsetFraction = 0.14f;
    internal const int North = 0;
    internal const int East = 1;
    internal const int South = 2;
    internal const int West = 3;
    internal static readonly int[] DeltaX = { 0, 1, 0, -1 };
    internal static readonly int[] DeltaZ = { 1, 0, -1, 0 };

    internal readonly struct Key : IEquatable<Key>
    {
        internal readonly long X;
        internal readonly long Z;
        internal Key(long x, long z) { X = x; Z = z; }
        public bool Equals(Key other) => X == other.X && Z == other.Z;
        public override bool Equals(object other) => other is Key key && Equals(key);
        public override int GetHashCode() => unchecked((int)Mix((ulong)X ^ Mix((ulong)Z)));
        public override string ToString() => X + ", " + Z;
    }

    internal sealed class Chunk
    {
        internal readonly Key Address;
        internal readonly int[] Openings = new int[RoomsPerChunk * RoomsPerChunk];
        internal readonly int[] RoomIds = new int[RoomsPerChunk * RoomsPerChunk];
        internal readonly float[] CeilingRatios = new float[RoomsPerChunk * RoomsPerChunk];
        private readonly float[] eastOffsets = new float[RoomsPerChunk * RoomsPerChunk];
        private readonly float[] northOffsets = new float[RoomsPerChunk * RoomsPerChunk];
        internal int RoomCount { get; set; } = RoomsPerChunk * RoomsPerChunk;
        internal Chunk(Key address)
        {
            Address = address;
            for (int i = 0; i < RoomIds.Length; i++) { RoomIds[i] = i; CeilingRatios[i] = 1f; }
        }
        internal bool IsOpen(int x, int z, int direction) => (Openings[z * RoomsPerChunk + x] & (1 << direction)) != 0;
        internal bool IsMerged(int x, int z, int direction)
        {
            int nx = x + DeltaX[direction], nz = z + DeltaZ[direction];
            return Inside(nx, nz) && RoomIds[z * RoomsPerChunk + x] == RoomIds[nz * RoomsPerChunk + nx];
        }
        // Offsets use the canonical positive X/Z direction, from either side of a wall.
        internal float WallOffset(int x, int z, int direction)
        {
            if (direction == East) return eastOffsets[z * RoomsPerChunk + x];
            if (direction == North) return northOffsets[z * RoomsPerChunk + x];
            if (direction == West) return x > 0 ? eastOffsets[z * RoomsPerChunk + x - 1] : 0f;
            return z > 0 ? northOffsets[(z - 1) * RoomsPerChunk + x] : 0f;
        }
        internal void SetWallOffset(int x, int z, int direction, float offset)
        {
            if (direction == East) eastOffsets[z * RoomsPerChunk + x] = offset;
            else northOffsets[z * RoomsPerChunk + x] = offset;
        }
        internal float CellArea(int x, int z)
        {
            return 1f + (1f - 2f * WallShoulderFraction) *
                (WallOffset(x, z, East) - WallOffset(x, z, West) +
                 WallOffset(x, z, North) - WallOffset(x, z, South));
        }
    }

    internal static ulong Hash(int seed, long x, long z, int salt = 0)
    {
        unchecked
        {
            return Mix((uint)seed ^ Mix((ulong)x + 0x9E3779B97F4A7C15UL) ^
                Mix((ulong)z + 0xD1B54A32D192ED03UL) ^ Mix((uint)salt + 0x94D049BB133111EBUL));
        }
    }

    internal static Chunk Generate(int seed, Key address, int layoutVersion = CurrentLayoutVersion)
    {
        Chunk result = new Chunk(address);
        bool[] visited = new bool[RoomsPerChunk * RoomsPerChunk];
        Stack<int> path = new Stack<int>();
        ulong state = Hash(seed, address.X, address.Z, 17);
        int initial = (int)(Next(ref state) % (uint)visited.Length);
        visited[initial] = true;
        path.Push(initial);
        int[] candidates = new int[4];

        // A spanning tree makes every local room and every boundary gateway reachable.
        while (path.Count > 0)
        {
            int cell = path.Peek();
            int x = cell % RoomsPerChunk;
            int z = cell / RoomsPerChunk;
            int count = 0;
            for (int direction = 0; direction < 4; direction++)
            {
                int nx = x + DeltaX[direction];
                int nz = z + DeltaZ[direction];
                if (Inside(nx, nz) && !visited[nz * RoomsPerChunk + nx]) candidates[count++] = direction;
            }

            if (count == 0) { path.Pop(); continue; }
            int selected = candidates[(int)(Next(ref state) % (uint)count)];
            int nextX = x + DeltaX[selected];
            int nextZ = z + DeltaZ[selected];
            OpenPair(result, x, z, selected);
            int nextCell = nextZ * RoomsPerChunk + nextX;
            visited[nextCell] = true;
            path.Push(nextCell);
        }

        // A few loops prevent a repetitive tree-only maze without risking isolation.
        for (int z = 0; z < RoomsPerChunk; z++)
        for (int x = 0; x < RoomsPerChunk; x++)
        {
            if (x + 1 < RoomsPerChunk && Next(ref state) % 100 < 12) OpenPair(result, x, z, East);
            if (z + 1 < RoomsPerChunk && Next(ref state) % 100 < 12) OpenPair(result, x, z, North);
        }

        // Both owners hash the exact same canonical edge, including at negative addresses.
        int east = Gateway(seed, address.X, address.Z, 0);
        int west = Gateway(seed, address.X - 1, address.Z, 0);
        int north = Gateway(seed, address.X, address.Z, 1);
        int south = Gateway(seed, address.X, address.Z - 1, 1);
        result.Openings[east * RoomsPerChunk + RoomsPerChunk - 1] |= 1 << East;
        result.Openings[west * RoomsPerChunk] |= 1 << West;
        result.Openings[(RoomsPerChunk - 1) * RoomsPerChunk + north] |= 1 << North;
        result.Openings[south] |= 1 << South;
        if (layoutVersion >= 2) GenerateFloorPlan(result, seed);
        return result;
    }

    private static void GenerateFloorPlan(Chunk chunk, int seed)
    {
        int count = chunk.RoomIds.Length;
        int[] sizes = new int[count];
        for (int i = 0; i < count; i++) sizes[i] = 1;
        var edges = new List<int>();
        for (int z = 0; z < RoomsPerChunk; z++)
        for (int x = 0; x < RoomsPerChunk; x++)
        {
            if (x + 1 < RoomsPerChunk && chunk.IsOpen(x, z, East)) edges.Add((z * RoomsPerChunk + x) * 2);
            if (z + 1 < RoomsPerChunk && chunk.IsOpen(x, z, North)) edges.Add((z * RoomsPerChunk + x) * 2 + 1);
        }
        edges.Sort((a, b) =>
        {
            int order = Hash(seed, chunk.Address.X, chunk.Address.Z, 311 + a)
                .CompareTo(Hash(seed, chunk.Address.X, chunk.Address.Z, 311 + b));
            return order != 0 ? order : a.CompareTo(b);
        });
        int target = 4 + (int)(Hash(seed, chunk.Address.X, chunk.Address.Z, 379) % 6);
        foreach (int edge in edges)
        {
            if (chunk.RoomCount <= target) break;
            int first = edge / 2, next = first + ((edge & 1) == 0 ? 1 : RoomsPerChunk);
            int a = chunk.RoomIds[first], b = chunk.RoomIds[next];
            if (a == b || sizes[a] + sizes[b] > 6) continue;
            int keep = Math.Min(a, b), remove = Math.Max(a, b);
            sizes[keep] += sizes[remove];
            for (int i = 0; i < count; i++) if (chunk.RoomIds[i] == remove) chunk.RoomIds[i] = keep;
            chunk.RoomCount--;
        }

        for (int z = 0; z < RoomsPerChunk; z++)
        for (int x = 0; x < RoomsPerChunk; x++)
        {
            int room = chunk.RoomIds[z * RoomsPerChunk + x];
            chunk.CeilingRatios[z * RoomsPerChunk + x] = 1f +
                (Hash(seed, chunk.Address.X, chunk.Address.Z, 401 + room) % 101) / 100f * 0.62f;
            foreach (int direction in new[] { East, North })
            {
                int nx = x + DeltaX[direction], nz = z + DeltaZ[direction];
                if (!Inside(nx, nz)) continue;
                if (chunk.IsMerged(x, z, direction))
                {
                    // Every edge inside the architectural room is completely absent,
                    // including headers; the navigation graph receives the same opening.
                    OpenPair(chunk, x, z, direction);
                    continue;
                }
                ulong shape = Hash(seed, chunk.Address.X, chunk.Address.Z, 431 + (z * RoomsPerChunk + x) * 2 + (direction == East ? 0 : 1));
                float offset = (0.055f + (shape % 1001) / 1000f * (MaximumWallOffsetFraction - 0.055f)) *
                    ((shape & 2048) == 0 ? -1f : 1f);
                chunk.SetWallOffset(x, z, direction, offset);
            }
        }
    }

    internal static long FloorDiv(long value, int divisor)
    {
        long result = value / divisor;
        return value % divisor < 0 ? result - 1 : result;
    }

    private static int Gateway(int seed, long x, long z, int axis) => (int)(Hash(seed, x, z, 101 + axis) % RoomsPerChunk);
    private static bool Inside(int x, int z) => x >= 0 && z >= 0 && x < RoomsPerChunk && z < RoomsPerChunk;

    private static void OpenPair(Chunk chunk, int x, int z, int direction)
    {
        chunk.Openings[z * RoomsPerChunk + x] |= 1 << direction;
        int next = (z + DeltaZ[direction]) * RoomsPerChunk + x + DeltaX[direction];
        chunk.Openings[next] |= 1 << ((direction + 2) % 4);
    }

    private static ulong Next(ref ulong state)
    {
        state = unchecked(state + 0x9E3779B97F4A7C15UL);
        return Mix(state);
    }

    private static ulong Mix(ulong value)
    {
        unchecked
        {
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
            return value ^ (value >> 31);
        }
    }
}
