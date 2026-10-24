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
    }

    private const int MaxAlbumPhotos = 12;
    private const int MaxAlbumEventCharacters = 192 * 1024;
    private AlbumDreamImportState albumDreamImportState;
    private readonly List<AlbumDreamPhotoPixels> albumPhotoSamples = new();
    private AlbumDreamProfile pendingAlbumDream;
    private string albumImportRequest = string.Empty;
    private string albumImportMessage = string.Empty;
    private float albumImportDeadline;
    private float albumDreamDistortion = 0.65f;
    private int albumSkippedPhotos;
    private bool IsAlbumDreamWorld => keywordProfile?.albumDream != null;

    private void OpenAlbumDreamMenu()
    {
        ClearAlbumDreamSelection();
        albumImportMessage = "把日常的色彩和轮廓，重组为一场只属于你的陌生梦境。";
        albumDreamImportState = AlbumDreamImportState.Consent;
    }

    private void DrawAlbumDreamMenu()
    {
        Matrix4x4 previousMatrix = GUI.matrix;
        float scale = Mathf.Max(0.3f, Mathf.Min(Screen.width / 680f, Screen.height / 600f));
        scale = Mathf.Min(scale, 1.6f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        try
        {
            float left = (Screen.width / scale - 620f) * 0.5f;
            float top = (Screen.height / scale - 550f) * 0.5f;
            GUI.color = new Color(0.025f, 0.035f, 0.06f, 0.96f);
            GUI.Box(new Rect(left, top, 620f, 550f), GUIContent.none);
            GUI.color = Color.white;
            GUI.Label(new Rect(left + 24f, top + 22f, 570f, 34f), "相册梦境 / 熟悉的陌生之地", titleStyle);
            GUI.Label(new Rect(left + 24f, top + 68f, 570f, 54f), "照片的配色、构图与轮廓会重组为生物皮肤和失序房间；检测到的人物或动物启发生物形态。游戏会持续生成新贴图、结构、陈设与动作。", compactWrapStyle);

            if (albumDreamImportState == AlbumDreamImportState.Review && pendingAlbumDream != null)
            {
                GUI.Label(new Rect(left + 24f, top + 136f, 570f, 28f), $"已提取 {pendingAlbumDream.sourcePhotoCount} 张照片的视觉线索", bodyStyle);
                for (int i = 0; i < 3; i++)
                {
                    GUI.color = new Color(pendingAlbumDream.paletteR[i], pendingAlbumDream.paletteG[i], pendingAlbumDream.paletteB[i]);
                    GUI.DrawTexture(new Rect(left + 24f + i * 192f, top + 176f, 180f, 62f), Texture2D.whiteTexture);
                }
                GUI.color = Color.white;
                GUI.Label(new Rect(left + 24f, top + 254f, 570f, 28f), $"明度 {pendingAlbumDream.meanLuminance:P0}   对比 {pendingAlbumDream.contrast:P0}   轮廓复杂度 {pendingAlbumDream.edgeComplexity:P0}", bodyStyle);
                int subjectCount = pendingAlbumDream.creatureSeeds?.Length ?? 0;
                GUI.Label(new Rect(left + 24f, top + 280f, 570f, 20f), subjectCount > 0
                    ? $"检测到 {subjectCount} 个生物形态线索 · 生成艺术化变体，不复制人物身份"
                    : "未检测到可靠的人物/动物线索，将使用程序生成的生物形态。", compactWrapStyle);
                GUI.Label(new Rect(left + 24f, top + 300f, 570f, 26f), $"扭曲强度 {albumDreamDistortion:P0}     朦胧 ← → 失序", bodyStyle);
                albumDreamDistortion = GUI.HorizontalSlider(new Rect(left + 24f, top + 340f, 570f, 30f), albumDreamDistortion, 0f, 1f);
                if (GUI.Button(new Rect(left + 24f, top + 398f, 362f, 44f), "由这些线索生成随机梦境"))
                {
                    GenerateAlbumDream();
                    return;
                }
                if (GUI.Button(new Rect(left + 402f, top + 398f, 192f, 44f), "清除并重新选择"))
                {
                    OpenAlbumDreamMenu();
                    return;
                }
            }
            else if (albumDreamImportState == AlbumDreamImportState.Importing)
            {
                GUI.Label(new Rect(left + 24f, top + 142f, 570f, 76f), "请在系统窗口中授权或选取照片。只处理本次允许访问的图片，最多 12 张。", compactWrapStyle);
                GUI.Label(new Rect(left + 24f, top + 238f, 570f, 34f), $"已接收 {albumPhotoSamples.Count} 张 · 正在本机抽取线索…", bodyStyle);
            }
            else
            {
                GUI.Label(new Rect(left + 24f, top + 138f, 570f, 84f), AlbumPhotoImportBridge.AvailabilityNote, compactWrapStyle);
                GUI.Label(new Rect(left + 24f, top + 232f, 570f, 116f), "处理方式：本机检测人物、动物及粗略身形。照片与识别结果不上传，不读取位置与拍摄时间，不识别身份。\n保存量化配色、抽象构图及贴图、结构、动作的生成配方；不保存原图或缩略图。未识别主体的照片仍可启发皮肤与环境。\n这是艺术化联想，不判断真实心理；新内容通过预算、通路或运动约束检查后应用。", compactWrapStyle);
#if UNITY_ANDROID && !UNITY_EDITOR
                GUI.Label(new Rect(left + 24f, top + 348f, 570f, 30f), "Android：本地模型可离线运行；识别 SDK 可能发送运行诊断数据。", compactWrapStyle);
#endif
                GUI.enabled = AlbumPhotoImportBridge.IsAvailable;
                if (GUI.Button(new Rect(left + 24f, top + 382f, 570f, 44f), "同意本机处理 · 打开相册选择"))
                {
                    BeginAlbumDreamImport();
                }
                GUI.enabled = true;
            }

            GUI.Label(new Rect(left + 24f, top + 454f, 570f, 44f), albumImportMessage, compactWrapStyle);
            if (GUI.Button(new Rect(left + 24f, top + 504f, 570f, 28f), albumDreamImportState == AlbumDreamImportState.Importing ? "取消导入并返回" : "清除本次选择并返回"))
            {
                ClearAlbumDreamSelection();
            }
        }
        finally
        {
            GUI.color = Color.white;
            GUI.enabled = true;
            GUI.matrix = previousMatrix;
        }
    }

    private void BeginAlbumDreamImport()
    {
        ClearAlbumDreamSelection();
        albumImportRequest = Guid.NewGuid().ToString("N");
        albumImportDeadline = Time.realtimeSinceStartup + 180f;
        albumDreamImportState = AlbumDreamImportState.Importing;
        albumImportMessage = "等待系统照片选择窗口。取消或拒绝授权不会生成世界。";
        // Some editor/native providers complete synchronously, so the request is live first.
        if (!AlbumPhotoImportBridge.Begin(gameObject.name, albumImportRequest, MaxAlbumPhotos) &&
            albumDreamImportState == AlbumDreamImportState.Importing)
        {
            FailAlbumDreamImport("当前平台无法打开相册。可以在 Unity 编辑器中选择导出的照片测试。");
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
            case "photo":
                if (albumPhotoSamples.Count >= MaxAlbumPhotos) return;
                if (!TryReadAlbumThumbnail(photoEvent.image, out AlbumDreamPhotoPixels pixels)) { albumSkippedPhotos++; return; }
                pixels.subjects = photoEvent.subjects;
                albumPhotoSamples.Add(pixels);
                break;
            case "complete":
                CompleteAlbumDreamImport();
                break;
            case "cancel": FailAlbumDreamImport("已取消照片选择。现有世界存档保持不变。"); break;
            case "denied": FailAlbumDreamImport("相册访问未获授权。可在系统设置中调整权限，或使用系统照片选择器重新选择。"); break;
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
        if (albumPhotoSamples.Count == 0)
        {
            FailAlbumDreamImport("没有可用照片。云端未下载的图片或不支持的格式可能被跳过。");
            return;
        }
        try
        {
            pendingAlbumDream = AlbumDreamAnalysis.Analyze(albumPhotoSamples, albumDreamDistortion);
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
        profile.summary = "记忆的配色 / 错位的画框 / 悬浮的轮廓 / 无限回廊";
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
                if (data?.keywordProfile?.albumDream?.sourcePhotoCount > 0) File.Delete(path);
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
