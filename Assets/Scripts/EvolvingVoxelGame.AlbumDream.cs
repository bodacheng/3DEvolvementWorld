using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private enum AlbumDreamImportState { Closed, Consent, Importing, Review }

    [Serializable]
    private sealed class AlbumPhotoEvent
    {
        public string requestId;
        public string kind;
        public string image;
        public AlbumDreamSubject[] subjects;
        public int total;
        public int selected;
        public int processed;
    }

    private const int MaxAlbumPhotos = AlbumPhotoImportBridge.MaxPhotos;
    private const int MaxAlbumEventCharacters = 192 * 1024;
    private AlbumDreamImportState albumDreamImportState;
    private readonly List<AlbumDreamPhotoPixels> albumPhotoSamples = new();
    private AlbumDreamProfile pendingAlbumDream;
    private string albumImportRequest = string.Empty;
    private string albumImportMessage = string.Empty;
    private float albumImportDeadline;
    private float albumDreamDistortion = 0.65f;
    private int albumSkippedPhotos;
    private int albumTotalPhotos, albumSelectedPhotos, albumProcessedPhotos;
    private bool IsAlbumDreamWorld => keywordProfile?.albumDream != null;

    private void OpenAlbumDreamMenu()
    {
        ClearAlbumDreamSelection();
        albumImportMessage = "把日常的色彩和轮廓，重组为一场只属于你的陌生梦境。";
        albumDreamImportState = AlbumDreamImportState.Consent;
    }

    private void BeginAlbumDreamImport()
    {
        ClearAlbumDreamSelection();
        albumImportRequest = Guid.NewGuid().ToString("N");
        albumImportDeadline = Time.realtimeSinceStartup + 300f;
        albumDreamImportState = AlbumDreamImportState.Importing;
        albumImportMessage = "等待系统相册选择窗口。选择一个相册后，游戏会自动合并其中的多张照片。";
        // Some editor/native providers complete synchronously, so the request is live first.
        if (!AlbumPhotoImportBridge.Begin(gameObject.name, albumImportRequest, MaxAlbumPhotos) &&
            albumDreamImportState == AlbumDreamImportState.Importing)
        {
            FailAlbumDreamImport("当前平台无法打开相册。可以在 Unity 编辑器中选择导出的相册文件夹测试。");
        }
    }

    private void TickAlbumDreamImport()
    {
        if (albumDreamImportState == AlbumDreamImportState.Importing && Time.realtimeSinceStartup > albumImportDeadline)
            FailAlbumDreamImport("相册导入已超时并取消。请选择已下载到本机的照片后重试。");
    }

    // UnitySendMessage / platform callbacks call this only on the Unity main thread.
    [UnityEngine.Scripting.Preserve]
    public void OnAlbumPhotoEvent(string json)
    {
        if (albumDreamImportState != AlbumDreamImportState.Importing || string.IsNullOrEmpty(albumImportRequest) ||
            string.IsNullOrEmpty(json) || json.Length > MaxAlbumEventCharacters) return;
        AlbumPhotoEvent photoEvent;
        try { photoEvent = JsonUtility.FromJson<AlbumPhotoEvent>(json); }
        catch (ArgumentException) { return; }
        if (photoEvent == null || photoEvent.requestId != albumImportRequest) return;
        switch (photoEvent.kind)
        {
            case "collection":
            case "progress":
                albumTotalPhotos = Mathf.Max(0, photoEvent.total);
                albumSelectedPhotos = Mathf.Clamp(photoEvent.selected, 0, MaxAlbumPhotos);
                albumProcessedPhotos = Mathf.Clamp(photoEvent.processed, albumProcessedPhotos, albumSelectedPhotos);
                // Timeout is for stalled work, not total album duration. Each
                // native item has its own bounded decoding/inference timeout.
                albumImportDeadline = Time.realtimeSinceStartup + 60f;
                break;
            case "photo":
                if (albumPhotoSamples.Count >= MaxAlbumPhotos) return;
                if (!TryReadAlbumThumbnail(photoEvent.image, out AlbumDreamPhotoPixels pixels)) { albumSkippedPhotos++; return; }
                pixels.subjects = photoEvent.subjects;
                albumPhotoSamples.Add(pixels);
                albumImportDeadline = Time.realtimeSinceStartup + 60f;
                break;
            case "complete":
                CompleteAlbumDreamImport();
                break;
            case "cancel": FailAlbumDreamImport("已取消照片选择。现有世界存档保持不变。"); break;
            case "denied": FailAlbumDreamImport("相册访问未获授权。请在系统设置中允许访问要导入的相册内容，再重新选择。"); break;
            case "error": FailAlbumDreamImport("未能读取所选照片。请重试已保存在本机的图片。"); break;
        }
    }

    private static bool TryReadAlbumThumbnail(string encoded, out AlbumDreamPhotoPixels photo)
    {
        photo = null;
        if (string.IsNullOrEmpty(encoded) || encoded.Length > 128 * 1024) return false;
        byte[] bytes = null;
        Texture2D texture = null;
        try
        {
            bytes = Convert.FromBase64String(encoded);
            // Only normalized small PNGs cross the native boundary. Validate IHDR BEFORE
            // asking Unity to allocate/decompress, including dimensions and compression.
            if (bytes.Length < 33 || bytes[0] != 137 || bytes[1] != 80 || bytes[2] != 78 || bytes[3] != 71 ||
                bytes[4] != 13 || bytes[5] != 10 || bytes[6] != 26 || bytes[7] != 10 ||
                bytes[8] != 0 || bytes[9] != 0 || bytes[10] != 0 || bytes[11] != 13 ||
                bytes[12] != 73 || bytes[13] != 72 || bytes[14] != 68 || bytes[15] != 82) return false;
            long width = ((long)bytes[16] << 24) | ((long)bytes[17] << 16) | ((long)bytes[18] << 8) | bytes[19];
            long height = ((long)bytes[20] << 24) | ((long)bytes[21] << 16) | ((long)bytes[22] << 8) | bytes[23];
            if (width < 1 || height < 1 || width > 128 || height > 128) return false;
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false) || texture.width != width || texture.height != height) return false;
            photo = new AlbumDreamPhotoPixels(texture.GetPixels32(), texture.width, texture.height);
            return true;
        }
        catch (Exception exception) when (exception is FormatException || exception is ArgumentException)
        {
            return false;
        }
        finally
        {
            if (bytes != null) Array.Clear(bytes, 0, bytes.Length);
            if (texture != null) Destroy(texture);
        }
    }

    private void CompleteAlbumDreamImport()
    {
        if (albumPhotoSamples.Count < 2)
        {
            FailAlbumDreamImport("至少需要 2 张可用照片组成相册。云端未下载、损坏或不支持的图片会被跳过。");
            return;
        }
        try
        {
            pendingAlbumDream = AlbumDreamAnalysis.Analyze(albumPhotoSamples, albumDreamDistortion);
            albumSkippedPhotos = Mathf.Max(albumSkippedPhotos, albumProcessedPhotos - albumPhotoSamples.Count);
            albumImportRequest = string.Empty;
            albumDreamImportState = AlbumDreamImportState.Review;
            albumImportMessage = albumSkippedPhotos > 0 ? $"已跳过 {albumSkippedPhotos} 张无法处理的图片。缩略图已从内存释放。" : "缩略图已从内存释放；现在只保留抽象视觉线索。";
        }
        catch (ArgumentException)
        {
            FailAlbumDreamImport("照片线索未能完成分析，请重新选择。");
        }
        finally { ReleaseAlbumPhotoSamples(); }
    }

    private void GenerateAlbumDream()
    {
        AlbumDreamProfile dream = AlbumDreamAnalysis.Sanitize(pendingAlbumDream);
        if (dream == null) return;
        dream.distortion = Mathf.Clamp01(albumDreamDistortion);
        KeywordWorldProfileData profile = CreateBackroomsKeywordProfile("相册梦境");
        profile.albumDream = dream;
        profile.summary = $"{dream.sourcePhotoCount} 张相册记忆 / 错位的画框 / 悬浮的轮廓 / 无限回廊";
        ClearAlbumDreamSelection();
        try { BuildWorldFromKeywordProfile(profile, true); }
        catch (Exception exception)
        {
            Debug.LogWarning("Album dream generation failed: " + exception.GetType().Name);
            menuMessage = "梦境生成未完成。可以重新选择照片或进入上次保存的世界。";
        }
    }

    private void FailAlbumDreamImport(string message)
    {
        ClearAlbumDreamSelection();
        albumImportMessage = message;
        albumDreamImportState = AlbumDreamImportState.Consent;
    }

    private void ReleaseAlbumPhotoSamples()
    {
        foreach (AlbumDreamPhotoPixels sample in albumPhotoSamples)
            if (sample?.pixels != null) Array.Clear(sample.pixels, 0, sample.pixels.Length);
        albumPhotoSamples.Clear();
    }

    private void ClearAlbumDreamSelection()
    {
        string cancelledRequest = albumImportRequest;
        albumImportRequest = string.Empty; // Invalidate first; Cancel can synchronously callback.
        albumDreamImportState = AlbumDreamImportState.Closed;
        if (!string.IsNullOrEmpty(cancelledRequest)) AlbumPhotoImportBridge.Cancel(cancelledRequest);
        ReleaseAlbumPhotoSamples();
        pendingAlbumDream = null;
        albumSkippedPhotos = 0;
        albumTotalPhotos = albumSelectedPhotos = albumProcessedPhotos = 0;
    }

    private void ForgetAlbumDreamData()
    {
        ClearAlbumDreamSelection();
        if (IsAlbumDreamWorld)
        {
            hasLoadedWorld = false; // Prevent shutdown autosave from recreating the removed profile.
            StopReferenceActivity();
            SetGameplayMode(false);
            ResetWorldRuntimeState();
            keywordProfile = CreateDefaultKeywordProfile(DefaultWorldKeyword);
        }
        bool failed = false;
        foreach (string suffix in new[] { string.Empty, ".bak", ".tmp" })
        {
            string path = savePath + suffix;
            if (!File.Exists(path)) continue;
            try
            {
                PersistentWorldData data = JsonUtility.FromJson<PersistentWorldData>(File.ReadAllText(path));
                // JsonUtility can materialize an empty inline object for a null
                // serializable field. A real imported recipe has source photos.
                if (data?.keywordProfile?.albumDream?.sourcePhotoCount > 0) {
                    DeleteDreamCreatureArchive(data.dreamCreatures?.archiveId);
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
            {
                failed = true;
            }
        }
        InitializeStartupMenu();
        menuMessage = failed ? "部分存档未能清除，请检查文件访问权限。" : "已清除相册梦境的线索与存档。系统相册授权可在系统设置中管理。";
    }
}
