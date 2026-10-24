using System;
using System.Collections.Generic;

// The room graph deliberately has no Unity or mutable-global-RNG dependency. A saved
// seed and a chunk address always recreate the same passages, regardless of visit order.
internal static class BackroomsTopology
{
    internal const int RoomsPerChunk = 4;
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
        internal Chunk(Key address) { Address = address; }
        internal bool IsOpen(int x, int z, int direction) => (Openings[z * RoomsPerChunk + x] & (1 << direction)) != 0;
    }

    internal static ulong Hash(int seed, long x, long z, int salt = 0)
    {
        unchecked
        {
            return Mix((uint)seed ^ Mix((ulong)x + 0x9E3779B97F4A7C15UL) ^
                Mix((ulong)z + 0xD1B54A32D192ED03UL) ^ Mix((uint)salt + 0x94D049BB133111EBUL));
        }
    }

    internal static Chunk Generate(int seed, Key address)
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
        return result;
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
