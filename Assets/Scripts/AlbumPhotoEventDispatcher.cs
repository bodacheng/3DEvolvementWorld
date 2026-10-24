using UnityEngine;

/// <summary>Moves native photo events onto Unity's update thread.</summary>
public sealed class AlbumPhotoEventDispatcher : MonoBehaviour
{
    private void Update()
    {
        AlbumPhotoImportBridge.DispatchPendingEvents();
    }
}
