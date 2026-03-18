using System;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    public void RebuildWorldFromScratch()
    {
        if (!Application.isPlaying || isLoadingOrGenerating || sessionState != WorldSessionState.InWorld)
        {
            return;
        }

        try
        {
            BuildWorldFromKeywordProfile(CloneProfile(keywordProfile), true);
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Failed to rebuild keyword world: {exception.Message}");
            SetStatus("这次重建没有完成，已经保留原来的上次世界存档。", 6f);
        }
    }
}
