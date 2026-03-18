using UnityEngine;

public sealed class VoxelBlock
{
    public Vector3Int Coordinates { get; private set; }
    public VoxelBlockType Type { get; private set; }
    public bool IsSolid { get; private set; }

    public VoxelBlock(Vector3Int coordinates, VoxelBlockType type, bool isSolid)
    {
        Initialize(coordinates, type, isSolid);
    }

    public void Initialize(Vector3Int coordinates, VoxelBlockType type, bool isSolid)
    {
        Coordinates = coordinates;
        Type = type;
        IsSolid = isSolid;
    }
}
