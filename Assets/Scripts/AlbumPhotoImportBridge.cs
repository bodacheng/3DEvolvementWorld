using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
#if UNITY_EDITOR
using System.IO;
using UnityEditor;
#endif

/// <summary>Imports user-authorized photos as temporary, metadata-free thumbnails.</summary>
public static class AlbumPhotoImportBridge
{
    public const int MaxPhotos = AlbumDreamAnalysis.MaximumPhotos;
    public const int ThumbnailMaxDimension = 128;

    [Serializable]
    private sealed class PhotoEvent
    {
        public string requestId;
        public string kind;
        public string image;
        public string message;
        public int total;
        public int selected;
        public int processed;
    }

    public static bool IsAvailable
    {
        get
        {
#if UNITY_EDITOR || UNITY_ANDROID || UNITY_IOS || UNITY_STANDALONE_OSX
            return true;
#else
            return false;
#endif
        }
    }

    public static string AvailabilityNote
    {
        get
        {
#if UNITY_EDITOR
            return "编辑器：选择一个导出的相册文件夹，合并其中的 PNG/JPG；超过 64 张时均匀抽样。单图 ≤32 MB / 2400 万像素；暂不识别人物或动物。";
#elif UNITY_ANDROID
            return "Android：选择一个相册文件夹，或多选同一相册的一组照片。只读取选定范围；超过 64 张时均匀抽样。";
#elif UNITY_STANDALONE_OSX
            return "macOS：授权后选择一个相册；合并其本地照片，超过 64 张时均匀抽样。也可明确选择已授权图库。";
#elif UNITY_IOS
            return "iOS：授权后选择整个相册；合并其中本地可用的照片，超过 64 张时均匀抽样。有限授权时只能读取获准内容。";
#else
            return "当前平台暂不支持照片导入。";
#endif
        }
    }

#if UNITY_IOS && !UNITY_EDITOR
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    private static extern void AlbumDream_PickPhotos(string receiver, string requestId, int maxPhotos);
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    private static extern void AlbumDream_CancelPhotos(string requestId);
#elif UNITY_STANDALONE_OSX && !UNITY_EDITOR
    [DllImport("AlbumDreamPhotos", CallingConvention = CallingConvention.Cdecl)]
    private static extern void AlbumDream_PickPhotos(string receiver, string requestId, int maxPhotos);
    [DllImport("AlbumDreamPhotos", CallingConvention = CallingConvention.Cdecl)]
    private static extern void AlbumDream_CancelPhotos(string requestId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NativeMessageCallback(IntPtr receiver, IntPtr json);
    [DllImport("AlbumDreamPhotos", CallingConvention = CallingConvention.Cdecl)]
    private static extern void AlbumDream_SetMessageCallback(NativeMessageCallback callback);
    private static readonly NativeMessageCallback MacMessageCallback = ReceiveMacMessage;
    private static readonly Queue<KeyValuePair<string, string>> PendingEvents = new Queue<KeyValuePair<string, string>>();
    private static AlbumPhotoEventDispatcher dispatcher;

    [AOT.MonoPInvokeCallback(typeof(NativeMessageCallback))]
    private static void ReceiveMacMessage(IntPtr receiver, IntPtr json)
    {
        // Native callbacks may arrive outside a Unity update. Never access Unity objects here.
        var target = Marshal.PtrToStringAnsi(receiver);
        var payload = Marshal.PtrToStringAnsi(json);
        if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(payload) || payload.Length > 192 * 1024)
            return;
        lock (PendingEvents)
        {
            if (PendingEvents.Count < MaxPhotos * 3 + 8)
                PendingEvents.Enqueue(new KeyValuePair<string, string>(target, payload));
        }
    }
#endif

    /// <summary>Call only after consent. The named active GameObject receives OnAlbumPhotoEvent(string).</summary>
    public static bool Begin(string receiver, string requestId, int maxPhotos = MaxPhotos)
    {
        if (string.IsNullOrEmpty(receiver) || string.IsNullOrEmpty(requestId))
            return false;
        maxPhotos = Mathf.Clamp(maxPhotos, 1, MaxPhotos);
        try
        {
#if UNITY_EDITOR
            PickEditorAlbum(receiver, requestId, maxPhotos);
#elif UNITY_ANDROID
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var picker = new AndroidJavaClass("com.albumdream.photos.AlbumDreamPhotoPicker"))
                picker.CallStatic("begin", activity, receiver, requestId, maxPhotos);
#elif UNITY_STANDALONE_OSX
            if (dispatcher == null)
            {
                var go = new GameObject("Album Photo Event Dispatcher");
                UnityEngine.Object.DontDestroyOnLoad(go);
                dispatcher = go.AddComponent<AlbumPhotoEventDispatcher>();
            }
            AlbumDream_SetMessageCallback(MacMessageCallback);
            AlbumDream_PickPhotos(receiver, requestId, maxPhotos);
#elif UNITY_IOS
            AlbumDream_PickPhotos(receiver, requestId, maxPhotos);
#else
            Send(receiver, requestId, "error", null, "当前平台暂不支持照片导入。");
            return false;
#endif
            return true;
        }
        catch (Exception)
        {
            // Paths, photo names, platform error details, and image bytes never enter logs.
            Send(receiver, requestId, "error", null, "无法启动照片选择器，请检查平台插件是否已正确打包。");
            return false;
        }
    }

    /// <summary>Stops an outstanding native request. Callbacks must also be checked against requestId.</summary>
    public static void Cancel(string requestId)
    {
        if (string.IsNullOrEmpty(requestId))
            return;
        try
        {
#if UNITY_EDITOR
            if (editorRequest == requestId) StopEditorImport();
#elif UNITY_ANDROID
            using (var picker = new AndroidJavaClass("com.albumdream.photos.AlbumDreamPhotoPicker"))
                picker.CallStatic("cancel", requestId);
#elif (UNITY_IOS || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            AlbumDream_CancelPhotos(requestId);
#endif
        }
        catch (Exception) { /* Clearing local memory must still succeed if the plugin is absent. */ }
        finally
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            // A cancellation may precede the next Update. Drop already-queued pixels now;
            // the receiver still rejects any native callback racing with cancellation.
            lock (PendingEvents)
            {
                var count = PendingEvents.Count;
                for (var i = 0; i < count; i++)
                {
                    var pending = PendingEvents.Dequeue();
                    PhotoEvent payload;
                    try { payload = JsonUtility.FromJson<PhotoEvent>(pending.Value); }
                    catch (ArgumentException) { continue; }
                    if (payload != null && payload.requestId != requestId)
                        PendingEvents.Enqueue(pending);
                }
            }
#endif
        }
    }

    internal static void DispatchPendingEvents()
    {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        for (var i = 0; i < 16; i++)
        {
            KeyValuePair<string, string> pending;
            lock (PendingEvents)
            {
                if (PendingEvents.Count == 0)
                    break;
                pending = PendingEvents.Dequeue();
            }
            Deliver(pending.Key, pending.Value);
        }
#endif
    }

    private static void Send(string receiver, string requestId, string kind, string image = null, string message = null,
        int total = 0, int selected = 0, int processed = 0)
    {
        Deliver(receiver, JsonUtility.ToJson(new PhotoEvent
        {
            requestId = requestId, kind = kind, image = image, message = message,
            total = total, selected = selected, processed = processed
        }));
    }

    private static void Deliver(string receiver, string json)
    {
        var target = GameObject.Find(receiver);
        if (target != null)
            target.SendMessage("OnAlbumPhotoEvent", json, SendMessageOptions.DontRequireReceiver);
    }

#if UNITY_EDITOR
    private static string editorReceiver, editorRequest;
    private static string[] editorPaths;
    private static int editorIndex, editorTotal;

    private static void PickEditorAlbum(string receiver, string requestId, int maxPhotos)
    {
        if (!string.IsNullOrEmpty(editorRequest))
        {
            Send(receiver, requestId, "error");
            return;
        }
        var folder = EditorUtility.OpenFolderPanel("选择导出的相册文件夹（只读取此文件夹的 PNG/JPG）", "", "");
        if (string.IsNullOrEmpty(folder)) { Send(receiver, requestId, "cancel"); return; }
        try
        {
            var paths = SelectEditorAlbumPaths(folder, maxPhotos, out var total);
            if (paths.Length < 2) { Send(receiver, requestId, "error"); return; }
            editorReceiver = receiver;
            editorRequest = requestId;
            editorPaths = paths;
            editorTotal = total;
            editorIndex = 0;
            Send(receiver, requestId, "collection", total: total, selected: paths.Length);
            EditorApplication.update += ImportNextEditorPhoto;
        }
        catch (UnauthorizedAccessException) { Send(receiver, requestId, "denied"); }
        catch (Exception) { Send(receiver, requestId, "error"); }
    }

    // Only the explicitly chosen folder is enumerated: no recursion or adjacent albums.
    // File count is bounded before sorting; pixel memory is allocated one photo at a time.
    internal static string[] SelectEditorAlbumPaths(string folder, int limit, out int total)
    {
        var files = new List<string>();
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly))
        {
            var extension = Path.GetExtension(path);
            if (!string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase)) continue;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            if (files.Count >= 100000) throw new InvalidDataException("Album exceeds file enumeration budget.");
            files.Add(path);
        }
        files.Sort(StringComparer.Ordinal);
        total = files.Count;
        int count = Math.Min(total, Mathf.Clamp(limit, 1, MaxPhotos));
        var selection = new string[count];
        for (int i = 0; i < count; i++)
            selection[i] = files[count <= 1 ? 0 : (int)((long)i * (total - 1) / (count - 1))];
        return selection;
    }

    private static void StopEditorImport()
    {
        EditorApplication.update -= ImportNextEditorPhoto;
        if (editorPaths != null) Array.Clear(editorPaths, 0, editorPaths.Length);
        editorPaths = null;
        editorReceiver = editorRequest = null;
        editorIndex = editorTotal = 0;
    }

    private static void ImportNextEditorPhoto()
    {
        if (editorPaths == null || string.IsNullOrEmpty(editorRequest)) { StopEditorImport(); return; }
        var receiver = editorReceiver;
        var request = editorRequest;
        if (editorIndex >= editorPaths.Length)
        {
            StopEditorImport();
            Send(receiver, request, "complete");
            return;
        }
        var path = editorPaths[editorIndex++];
        var encoded = ReadEditorThumbnail(path);
        if (editorRequest != request) return;
        if (encoded != null) Send(receiver, request, "photo", encoded);
        Send(receiver, request, "progress", total: editorTotal, selected: editorPaths.Length, processed: editorIndex);
    }

    private static string ReadEditorThumbnail(string path)
    {
        Texture2D source = null;
        Texture2D thumbnail = null;
        byte[] original = null;
        try
        {
            // Unity's editor decoder allocates the full image: reject huge compressed and decoded inputs first.
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length < 16 || stream.Length > 32L * 1024 * 1024)
                    throw new InvalidDataException();
                original = new byte[(int)stream.Length];
                var offset = 0;
                while (offset < original.Length)
                {
                    var read = stream.Read(original, offset, original.Length - offset);
                    if (read <= 0)
                        throw new InvalidDataException();
                    offset += read;
                }
            }
            if (!TryReadDimensions(original, out var width, out var height, out var orientation)
                || width <= 0 || height <= 0 || width > 16000 || height > 16000
                || (long)width * height > 24000000)
                throw new InvalidDataException();
            source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(source, original, false) || source.width != width || source.height != height)
                throw new InvalidDataException();
            var orientedWidth = orientation >= 5 ? height : width;
            var orientedHeight = orientation >= 5 ? width : height;
            var scale = Mathf.Min(1f, ThumbnailMaxDimension / (float)Mathf.Max(orientedWidth, orientedHeight));
            var tw = Mathf.Max(1, Mathf.RoundToInt(orientedWidth * scale));
            var th = Mathf.Max(1, Mathf.RoundToInt(orientedHeight * scale));
            // Preserve alpha so the analysis layer can discard hidden RGB and
            // composite transparency consistently across editor and native imports.
            thumbnail = new Texture2D(tw, th, TextureFormat.RGBA32, false);
            for (var y = 0; y < th; y++)
            for (var x = 0; x < tw; x++)
            {
                var u = (x + 0.5f) / tw;
                var v = (y + 0.5f) / th;
                float sx, sy;
                switch (orientation)
                {
                    case 2: sx = 1 - u; sy = v; break;
                    case 3: sx = 1 - u; sy = 1 - v; break;
                    case 4: sx = u; sy = 1 - v; break;
                    case 5: sx = v; sy = u; break;
                    case 6: sx = v; sy = 1 - u; break;
                    case 7: sx = 1 - v; sy = 1 - u; break;
                    case 8: sx = 1 - v; sy = u; break;
                    default: sx = u; sy = v; break;
                }
                thumbnail.SetPixel(x, th - 1 - y, source.GetPixelBilinear(sx, 1 - sy));
            }
            thumbnail.Apply(false, false);
            var png = thumbnail.EncodeToPNG();
            try { return Convert.ToBase64String(png); }
            finally { Array.Clear(png, 0, png.Length); }
        }
        catch (Exception) { return null; }
        finally
        {
            if (original != null)
                Array.Clear(original, 0, original.Length);
            if (source != null)
                UnityEngine.Object.DestroyImmediate(source);
            if (thumbnail != null)
                UnityEngine.Object.DestroyImmediate(thumbnail);
        }
    }

    private static bool TryReadDimensions(byte[] bytes, out int width, out int height, out int orientation)
    {
        width = height = 0;
        orientation = 1;
        if (bytes.Length >= 33 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71
            && bytes[4] == 13 && bytes[5] == 10 && bytes[6] == 26 && bytes[7] == 10
            && bytes[8] == 0 && bytes[9] == 0 && bytes[10] == 0 && bytes[11] == 13
            && bytes[12] == 73 && bytes[13] == 72 && bytes[14] == 68 && bytes[15] == 82)
        {
            width = ReadInt32(bytes, 16, false);
            height = ReadInt32(bytes, 20, false);
            return true;
        }
        if (bytes.Length < 4 || bytes[0] != 0xff || bytes[1] != 0xd8)
            return false;
        var cursor = 2;
        while (cursor + 3 < bytes.Length)
        {
            if (bytes[cursor++] != 0xff)
                return false;
            while (cursor < bytes.Length && bytes[cursor] == 0xff)
                cursor++;
            if (cursor >= bytes.Length)
                return false;
            var marker = bytes[cursor++];
            if (marker == 0xda || marker == 0xd9)
                break;
            if (marker == 0x01 || marker >= 0xd0 && marker <= 0xd7)
                continue;
            if (cursor + 1 >= bytes.Length)
                return false;
            var length = (bytes[cursor] << 8) | bytes[cursor + 1];
            if (length < 2 || length > bytes.Length - cursor)
                return false;
            if (marker == 0xe1 && length >= 16)
            {
                var candidate = ReadExifOrientation(bytes, cursor + 2, cursor + length);
                if (candidate > 0)
                    orientation = candidate;
            }
            if ((marker >= 0xc0 && marker <= 0xc3 || marker >= 0xc5 && marker <= 0xc7
                || marker >= 0xc9 && marker <= 0xcb || marker >= 0xcd && marker <= 0xcf) && length >= 8)
            {
                // Never preflight one frame and accidentally decode a different-size frame.
                if (width > 0 || height > 0)
                    return false;
                height = (bytes[cursor + 3] << 8) | bytes[cursor + 4];
                width = (bytes[cursor + 5] << 8) | bytes[cursor + 6];
            }
            cursor += length;
        }
        return width > 0 && height > 0;
    }

    private static int ReadExifOrientation(byte[] bytes, int start, int end)
    {
        if (start + 14 > end || bytes[start] != 'E' || bytes[start + 1] != 'x'
            || bytes[start + 2] != 'i' || bytes[start + 3] != 'f' || bytes[start + 4] != 0 || bytes[start + 5] != 0)
            return 0;
        var tiff = start + 6;
        var little = bytes[tiff] == 'I' && bytes[tiff + 1] == 'I';
        if (!little && (bytes[tiff] != 'M' || bytes[tiff + 1] != 'M'))
            return 0;
        if (ReadUInt16(bytes, tiff + 2, little) != 42)
            return 0;
        var offset = ReadInt32(bytes, tiff + 4, little);
        if (offset < 8 || offset > end - tiff - 2)
            return 0;
        var directory = tiff + offset;
        var count = ReadUInt16(bytes, directory, little);
        for (var i = 0; i < count; i++)
        {
            var entry = directory + 2 + i * 12;
            if (entry + 12 > end)
                break;
            if (ReadUInt16(bytes, entry, little) == 0x112 && ReadUInt16(bytes, entry + 2, little) == 3
                && ReadInt32(bytes, entry + 4, little) == 1)
            {
                var orientation = ReadUInt16(bytes, entry + 8, little);
                return orientation >= 1 && orientation <= 8 ? orientation : 0;
            }
        }
        return 0;
    }

    private static int ReadUInt16(byte[] bytes, int offset, bool little)
    {
        return little ? bytes[offset] | bytes[offset + 1] << 8 : bytes[offset] << 8 | bytes[offset + 1];
    }

    private static int ReadInt32(byte[] bytes, int offset, bool little)
    {
        return little
            ? bytes[offset] | bytes[offset + 1] << 8 | bytes[offset + 2] << 16 | bytes[offset + 3] << 24
            : bytes[offset] << 24 | bytes[offset + 1] << 16 | bytes[offset + 2] << 8 | bytes[offset + 3];
    }
#endif
}
