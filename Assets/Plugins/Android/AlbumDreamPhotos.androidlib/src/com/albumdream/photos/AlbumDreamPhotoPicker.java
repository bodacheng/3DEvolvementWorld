package com.albumdream.photos;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ClipData;
import android.content.Intent;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Matrix;
import android.media.ExifInterface;
import android.net.Uri;
import android.os.Bundle;
import android.os.CancellationSignal;
import android.os.Handler;
import android.os.Looper;
import android.provider.DocumentsContract;
import android.util.Base64;

import org.json.JSONObject;
import org.json.JSONArray;
import com.google.android.gms.tasks.Task;
import com.google.android.gms.tasks.Tasks;
import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.label.ImageLabel;
import com.google.mlkit.vision.label.ImageLabeler;
import com.google.mlkit.vision.label.ImageLabeling;
import com.google.mlkit.vision.label.defaults.ImageLabelerOptions;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.LinkedHashMap;
import java.util.Map;

import java.io.ByteArrayOutputStream;
import java.io.FilterInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.lang.ref.WeakReference;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;

/** Explicitly selected album folder or image collection. No broad storage or persisted grants. */
public final class AlbumDreamPhotoPicker extends Activity {
    private static final int PICK_PHOTOS = 6839;
    private static final int PICK_ALBUM = 6840;
    private static final int MAX_PHOTOS = 64;
    private static final int THUMBNAIL_EDGE = 128;
    private static final long MAX_IMAGE_BYTES = 32L * 1024 * 1024;
    private static final Handler MAIN = new Handler(Looper.getMainLooper());
    // Access these three fields only on the Android UI thread.
    private static WeakReference<AlbumDreamPhotoPicker> active = new WeakReference<>(null);
    private static String activeRequest;
    private static String activeReceiver;

    private String receiver;
    private String requestId;
    private int maxPhotos;
    private int collectionTotal;
    private volatile boolean stopped;
    private boolean terminal;
    private boolean processing;
    private boolean pickerLaunched;
    private AlertDialog sourceChooser;
    private volatile InputStream activeStream;
    private volatile CancellationSignal folderQuery;
    private ImageLabeler subjectLabeler;
    private boolean subjectInferenceTimedOut;
    private final Runnable timeout = () -> finishRequest("error", "照片处理超时，请选择本地可用的照片后重试。");

    public static void begin(Activity host, String receiver, String requestId, int requestedCount) {
        if (host == null || receiver == null || requestId == null) return;
        host.runOnUiThread(() -> {
            if (activeRequest != null) {
                send(receiver, requestId, "error", null, "照片选择器正在使用中，请先完成或取消当前选择。");
                return;
            }
            activeRequest = requestId;
            activeReceiver = receiver;
            try {
                Intent bridge = new Intent(host, AlbumDreamPhotoPicker.class);
                bridge.putExtra("receiver", receiver);
                bridge.putExtra("requestId", requestId);
                bridge.putExtra("maxPhotos", Math.max(1, Math.min(MAX_PHOTOS, requestedCount)));
                host.startActivity(bridge);
            } catch (Exception ignored) {
                activeRequest = null;
                activeReceiver = null;
                send(receiver, requestId, "error", null, "无法启动系统照片选择器。");
            }
        });
    }

    public static void cancel(String requestId) {
        MAIN.post(() -> {
            if (requestId == null || !requestId.equals(activeRequest)) return;
            AlbumDreamPhotoPicker picker = active.get();
            if (picker != null) {
                // The launched system document activity belongs to this request.
                try { picker.finishActivity(PICK_PHOTOS); } catch (Exception ignored) { }
                try { picker.finishActivity(PICK_ALBUM); } catch (Exception ignored) { }
                picker.finishRequest("cancel", null);
            } else {
                String receiver = activeReceiver;
                activeRequest = null;
                activeReceiver = null;
                send(receiver, requestId, "cancel", null, null);
            }
        });
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        receiver = getIntent().getStringExtra("receiver");
        requestId = getIntent().getStringExtra("requestId");
        maxPhotos = Math.max(1, Math.min(MAX_PHOTOS, getIntent().getIntExtra("maxPhotos", MAX_PHOTOS)));
        if (receiver == null || requestId == null || !requestId.equals(activeRequest)) {
            stopped = true;
            terminal = true;
            finish();
            return;
        }
        active = new WeakReference<>(this);
        pickerLaunched = state != null && state.getBoolean("launched", false);
        if (pickerLaunched) return;
        sourceChooser = new AlertDialog.Builder(this)
                .setTitle("选择相册来源")
                .setMessage("选择一个相册文件夹，自动合并其中的图片。超过 64 张时均匀抽样；也可从系统相册多选一组照片。")
                .setPositiveButton("选择相册文件夹", (dialog, which) -> launchPicker(true))
                .setNeutralButton("从系统相册多选", (dialog, which) -> launchPicker(false))
                .setNegativeButton("取消", (dialog, which) -> finishRequest("cancel", null))
                .setOnCancelListener(dialog -> finishRequest("cancel", null))
                .show();
    }

    private void launchPicker(boolean albumFolder) {
        if (stopped) return;
        sourceChooser = null;
        try {
            Intent picker = new Intent(albumFolder ? Intent.ACTION_OPEN_DOCUMENT_TREE : Intent.ACTION_OPEN_DOCUMENT);
            if (!albumFolder) {
                picker.addCategory(Intent.CATEGORY_OPENABLE);
                picker.setType("image/*");
                picker.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
            }
            picker.putExtra(Intent.EXTRA_LOCAL_ONLY, true);
            picker.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            pickerLaunched = true;
            startActivityForResult(picker, albumFolder ? PICK_ALBUM : PICK_PHOTOS);
        } catch (SecurityException ignored) {
            finishRequest("denied", "系统未允许选择照片。");
        } catch (Exception ignored) {
            finishRequest("error", "此设备没有可用的照片选择器。");
        }
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        state.putBoolean("launched", pickerLaunched);
        super.onSaveInstanceState(state);
    }

    @Override protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if ((requestCode != PICK_PHOTOS && requestCode != PICK_ALBUM) || stopped) return;
        pickerLaunched = false;
        if (resultCode != RESULT_OK || data == null) {
            finishRequest("cancel", null);
            return;
        }
        if (requestCode == PICK_ALBUM) {
            Uri tree = data.getData();
            if (tree == null || !"content".equals(tree.getScheme()) || !DocumentsContract.isTreeUri(tree)) {
                finishRequest("error", "请选择包含照片的相册文件夹。");
                return;
            }
            processing = true;
            MAIN.postDelayed(timeout, 60000);
            Thread worker = new Thread(() -> readAlbumFolder(tree), "AlbumDreamFolderImport");
            worker.setDaemon(true);
            worker.start();
            return;
        }
        LinkedHashSet<Uri> selected = new LinkedHashSet<>();
        ClipData clip = data.getClipData();
        if (clip != null) {
            collectionTotal = clip.getItemCount();
            int sampleCount = Math.min(collectionTotal, maxPhotos);
            for (int i = 0; i < sampleCount; i++) {
                int index = sampleCount <= 1 ? 0 : (int) ((long) i * (collectionTotal - 1) / (sampleCount - 1));
                Uri uri = clip.getItemAt(index).getUri();
                if (uri != null && "content".equals(uri.getScheme())) selected.add(uri);
            }
        } else if (data.getData() != null && "content".equals(data.getData().getScheme())) {
            selected.add(data.getData());
            collectionTotal = 1;
        }
        if (selected.size() < 2) {
            finishRequest("error", "请多选至少两张可用照片，组成用于生成世界的相册集合。");
            return;
        }
        startPhotoImport(new ArrayList<>(selected));
    }

    private static final class AlbumDocument {
        final String id, name;
        AlbumDocument(String id, String name) { this.id = id; this.name = name; }
    }

    // SAF grants only this chosen tree. Read direct children, never recurse into
    // other albums. A cancellable query and bounded list keep provider work finite.
    private void readAlbumFolder(Uri tree) {
        CancellationSignal signal = new CancellationSignal();
        folderQuery = signal;
        try {
            if (stopped) return;
            Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree));
            String[] columns = { DocumentsContract.Document.COLUMN_DOCUMENT_ID,
                    DocumentsContract.Document.COLUMN_DISPLAY_NAME, DocumentsContract.Document.COLUMN_MIME_TYPE };
            List<AlbumDocument> documents = new ArrayList<>();
            try (Cursor cursor = getContentResolver().query(children, columns, null, null, null, signal)) {
                if (cursor == null) throw new IOException("Album unavailable");
                int scanned = 0;
                while (!stopped && cursor.moveToNext()) {
                    if (++scanned > 100000) throw new IOException("Album listing exceeds budget");
                    String mime = cursor.getString(2), id = cursor.getString(0), name = cursor.getString(1);
                    if (id != null && mime != null && mime.startsWith("image/"))
                        documents.add(new AlbumDocument(id, name == null ? "" : name));
                }
            }
            if (stopped) return;
            documents.sort((a, b) -> { int order = a.name.compareTo(b.name); return order != 0 ? order : a.id.compareTo(b.id); });
            final int total = documents.size();
            int planned = Math.min(total, maxPhotos);
            List<Uri> photos = new ArrayList<>(planned);
            for (int i = 0; i < planned; i++) {
                int index = planned <= 1 ? 0 : (int) ((long) i * (total - 1) / (planned - 1));
                photos.add(DocumentsContract.buildDocumentUriUsingTree(tree, documents.get(index).id));
            }
            documents.clear();
            MAIN.post(() -> {
                if (stopped) { photos.clear(); return; }
                collectionTotal = total;
                startPhotoImport(photos);
            });
        } catch (SecurityException ignored) {
            MAIN.post(() -> { if (!stopped) finishRequest("denied", "未获准读取所选相册文件夹。"); });
        } catch (Exception ignored) {
            MAIN.post(() -> { if (!stopped) finishRequest("error", "无法读取这个相册文件夹，请选择本地图片文件夹或使用多选入口。"); });
        } finally { if (folderQuery == signal) folderQuery = null; }
    }

    private void startPhotoImport(List<Uri> photos) {
        if (stopped) { photos.clear(); return; }
        if (photos.size() < 2) {
            photos.clear();
            finishRequest("error", "相册内至少需要两张可用图片；请直接选择存放图片的文件夹。");
            return;
        }
        // No takePersistableUriPermission: a future session requires a fresh selection.
        processing = true;
        send(receiver, requestId, "collection", null, null, null, collectionTotal, photos.size(), 0);
        MAIN.removeCallbacks(timeout);
        MAIN.postDelayed(timeout, 60000);
        Thread worker = new Thread(() -> importPhotos(photos), "AlbumDreamThumbnailImport");
        worker.setDaemon(true);
        worker.start();
    }

    private void importPhotos(List<Uri> photos) {
        int imported = 0;
        int denied = 0;
        int processed = 0;
        final int planned = photos.size();
        try {
            subjectLabeler = ImageLabeling.getClient(new ImageLabelerOptions.Builder().setConfidenceThreshold(0.75f).build());
        } catch (Exception | LinkageError ignored) { /* Unknown subjects are a valid fallback. */ }
        for (Uri uri : photos) {
            if (stopped) break;
            try {
                PhotoContent content = thumbnail(uri);
                if (content != null && !stopped) {
                    imported++;
                    MAIN.post(() -> {
                        if (!stopped) send(receiver, requestId, "photo", content.png, null, content.subjects);
                    });
                }
            } catch (SecurityException ignored) {
                denied++;
            } catch (Exception | OutOfMemoryError ignored) {
                // Only a generic completion message is exposed; never log a path, URI, or pixels.
            }
            final int completed = ++processed;
            MAIN.post(() -> {
                if (stopped) return;
                MAIN.removeCallbacks(timeout);
                MAIN.postDelayed(timeout, 60000);
                send(receiver, requestId, "progress", null, null, null, collectionTotal, planned, completed);
            });
        }
        if (subjectLabeler != null) { subjectLabeler.close(); subjectLabeler = null; }
        final int count = imported;
        final int rejected = denied;
        final int selectedCount = photos.size();
        photos.clear();
        MAIN.post(() -> {
            if (stopped) return;
            if (count > 0) finishRequest("complete", count < selectedCount ? "部分所选照片无法读取，已跳过。" : null);
            else finishRequest(rejected > 0 ? "denied" : "error", "无法读取所选照片，请改选本地可用的图片。");
        });
    }

    private static final class PhotoContent {
        final String png;
        final JSONArray subjects;
        PhotoContent(String png, JSONArray subjects) { this.png = png; this.subjects = subjects; }
    }

    private PhotoContent thumbnail(Uri uri) throws IOException {
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inJustDecodeBounds = true;
        try (InputStream input = openBounded(uri, 2L * 1024 * 1024)) {
            BitmapFactory.decodeStream(input, null, options);
        } finally { activeStream = null; }
        if (stopped || options.outWidth <= 0 || options.outHeight <= 0
                || options.outWidth > 100000 || options.outHeight > 100000
                || (long) options.outWidth * options.outHeight > 1000000000L) return null;
        options.inJustDecodeBounds = false;
        options.inSampleSize = 1;
        while (Math.max(options.outWidth, options.outHeight) / options.inSampleSize > 512)
            options.inSampleSize *= 2;
        options.inPreferredConfig = Bitmap.Config.ARGB_8888;
        options.inScaled = false;
        Bitmap decoded = null;
        Bitmap oriented = null;
        Bitmap scaled = null;
        try {
            try (InputStream input = openBounded(uri, MAX_IMAGE_BYTES)) {
                decoded = BitmapFactory.decodeStream(input, null, options);
            } finally { activeStream = null; }
            if (decoded == null || stopped) return null;
            int orientation = ExifInterface.ORIENTATION_NORMAL;
            try (InputStream input = openBounded(uri, 2L * 1024 * 1024)) {
                orientation = new ExifInterface(input).getAttributeInt(ExifInterface.TAG_ORIENTATION,
                        ExifInterface.ORIENTATION_NORMAL);
            } catch (IOException ignored) {
                // Formats without EXIF are still valid images.
            } finally { activeStream = null; }
            if (stopped) return null;
            Matrix matrix = orientationMatrix(orientation);
            oriented = Bitmap.createBitmap(decoded, 0, 0, decoded.getWidth(), decoded.getHeight(), matrix, true);
            float scale = Math.min(1f, THUMBNAIL_EDGE / (float) Math.max(oriented.getWidth(), oriented.getHeight()));
            int width = Math.max(1, Math.round(oriented.getWidth() * scale));
            int height = Math.max(1, Math.round(oriented.getHeight() * scale));
            scaled = Bitmap.createScaledBitmap(oriented, width, height, true);
            JSONArray subjects = recognizeSubjects(oriented);
            if (stopped) return null;
            // A fresh PNG encodes pixels only, never the source's EXIF, filename, location, or timestamps.
            ByteArrayOutputStream buffer = new ByteArrayOutputStream(65536);
            if (!scaled.compress(Bitmap.CompressFormat.PNG, 100, buffer) || stopped) return null;
            byte[] png = buffer.toByteArray();
            return png.length <= 100000 ? new PhotoContent(Base64.encodeToString(png, Base64.NO_WRAP), subjects) : null;
        } finally {
            if (scaled != null && scaled != oriented && scaled != decoded) scaled.recycle();
            if (oriented != null && oriented != decoded) oriented.recycle();
            if (decoded != null) decoded.recycle();
        }
    }

    // Image classification is deliberately not described as a body detector:
    // Android seeds use species-level categories and unmeasured default anatomy.
    // Input is a temporary native bitmap; no face identity or labels are retained.
    private JSONArray recognizeSubjects(Bitmap image) {
        JSONArray result = new JSONArray();
        if (subjectLabeler == null || subjectInferenceTimedOut || stopped) return result;
        Bitmap inferenceCopy = image.copy(Bitmap.Config.ARGB_8888, false);
        if (inferenceCopy == null) return result;
        Task<List<ImageLabel>> task = null;
        try {
            task = subjectLabeler.process(InputImage.fromBitmap(inferenceCopy, 0));
            List<ImageLabel> labels = Tasks.await(task, 8, TimeUnit.SECONDS);
            if (stopped) return result;
            Map<String, Float> kinds = new LinkedHashMap<>();
            for (ImageLabel label : labels) {
                if (label.getConfidence() < 0.75f) continue;
                String kind = subjectKind(label.getIndex());
                if (kind == null) continue;
                Float old = kinds.get(kind);
                if (old == null || label.getConfidence() > old) kinds.put(kind, label.getConfidence());
            }
            for (Map.Entry<String, Float> entry : kinds.entrySet()) {
                JSONObject subject = new JSONObject();
                subject.put("kind", entry.getKey());
                subject.put("confidence", entry.getValue());
                subject.put("bodyAspect", "human".equals(entry.getKey()) ? 0.5 : 1.5);
                subject.put("limbRatio", 0.75);
                subject.put("proportionsMeasured", false);
                result.put(subject);
                if (result.length() >= 4) break;
            }
        } catch (TimeoutException ignored) {
            // Do not queue more work behind a stuck inference request.
            subjectInferenceTimedOut = true;
        } catch (Exception | LinkageError ignored) {
            // Classification failure preserves the photo and uses abstract monsters.
        } finally {
            if (task == null || task.isComplete()) inferenceCopy.recycle();
            else task.addOnCompleteListener(Runnable::run, completed -> inferenceCopy.recycle());
        }
        return result;
    }

    // Exact indices from ML Kit's documented bundled label map. Never interpret
    // "hot dog", toy, costume, smile, or appearance attributes as a subject.
    private static String subjectKind(int index) {
        switch (index) {
            case 66: return "human";
            case 20: case 174: case 268: case 338: return "bird";
            case 35: case 55: case 61: case 113: case 118: case 178:
            case 192: case 213: case 221: case 269: case 360: case 369:
            case 405: case 413: return "quadruped";
            case 33: case 223: case 340: case 341: case 372: case 400: return "animal";
            default: return null;
        }
    }

    private InputStream openBounded(Uri uri, long limit) throws IOException {
        if (stopped) throw new IOException("Cancelled");
        InputStream input = getContentResolver().openInputStream(uri);
        if (input == null) throw new IOException("Unavailable");
        InputStream bounded = new LimitedInputStream(input, limit);
        activeStream = bounded;
        if (stopped) {
            bounded.close();
            throw new IOException("Cancelled");
        }
        return bounded;
    }

    private static Matrix orientationMatrix(int orientation) {
        Matrix matrix = new Matrix();
        switch (orientation) {
            case ExifInterface.ORIENTATION_FLIP_HORIZONTAL: matrix.setScale(-1, 1); break;
            case ExifInterface.ORIENTATION_ROTATE_180: matrix.setRotate(180); break;
            case ExifInterface.ORIENTATION_FLIP_VERTICAL: matrix.setScale(1, -1); break;
            case ExifInterface.ORIENTATION_TRANSPOSE: matrix.setRotate(90); matrix.postScale(-1, 1); break;
            case ExifInterface.ORIENTATION_ROTATE_90: matrix.setRotate(90); break;
            case ExifInterface.ORIENTATION_TRANSVERSE: matrix.setRotate(-90); matrix.postScale(-1, 1); break;
            case ExifInterface.ORIENTATION_ROTATE_270: matrix.setRotate(270); break;
            default: break;
        }
        return matrix;
    }

    private void finishRequest(String kind, String message) {
        if (terminal) return;
        terminal = true;
        stopped = true;
        MAIN.removeCallbacks(timeout);
        if (sourceChooser != null) { sourceChooser.dismiss(); sourceChooser = null; }
        InputStream pending = activeStream;
        CancellationSignal query = folderQuery;
        activeStream = null;
        folderQuery = null;
        if (pending != null || query != null) {
            // Closing an outstanding provider stream can block; keep that work off the UI thread.
            Thread closer = new Thread(() -> {
                if (query != null) query.cancel();
                if (pending != null) try { pending.close(); } catch (IOException ignored) { }
            }, "AlbumDreamClose");
            closer.setDaemon(true);
            closer.start();
        }
        if (requestId != null && requestId.equals(activeRequest)) {
            activeRequest = null;
            activeReceiver = null;
            active.clear();
        }
        send(receiver, requestId, kind, null, message);
        finish();
    }

    @Override protected void onDestroy() {
        // A worker belongs to this exact Activity; cancel it if Android recreates that Activity.
        if (!terminal && (!isChangingConfigurations() || processing)) finishRequest("cancel", null);
        super.onDestroy();
    }

    private static void send(String receiver, String requestId, String kind, String image, String message) {
        send(receiver, requestId, kind, image, message, null);
    }

    private static void send(String receiver, String requestId, String kind, String image, String message, JSONArray subjects) {
        send(receiver, requestId, kind, image, message, subjects, 0, 0, 0);
    }

    private static void send(String receiver, String requestId, String kind, String image, String message, JSONArray subjects, int total, int selected, int processed) {
        if (receiver == null || requestId == null) return;
        try {
            JSONObject payload = new JSONObject();
            payload.put("requestId", requestId);
            payload.put("kind", kind);
            payload.put("total", total);
            payload.put("selected", selected);
            payload.put("processed", processed);
            if (image != null) payload.put("image", image);
            if (subjects != null) payload.put("subjects", subjects);
            if (message != null) payload.put("message", message);
            // Reflection keeps this library independent of Unity's version-specific Java jar.
            Class.forName("com.unity3d.player.UnityPlayer")
                .getMethod("UnitySendMessage", String.class, String.class, String.class)
                .invoke(null, receiver, "OnAlbumPhotoEvent", payload.toString());
        } catch (Exception ignored) { }
    }

    private static final class LimitedInputStream extends FilterInputStream {
        private long remaining;
        LimitedInputStream(InputStream input, long maximum) { super(input); remaining = maximum; }
        @Override public int read() throws IOException {
            if (remaining <= 0) throw new IOException("Image byte limit");
            int value = in.read();
            if (value >= 0) remaining--;
            return value;
        }
        @Override public int read(byte[] buffer, int offset, int length) throws IOException {
            if (length == 0) return 0;
            if (remaining <= 0) throw new IOException("Image byte limit");
            int count = in.read(buffer, offset, (int) Math.min(length, remaining));
            if (count > 0) remaining -= count;
            return count;
        }
        @Override public long skip(long count) throws IOException {
            long skipped = in.skip(Math.min(count, remaining));
            remaining -= skipped;
            return skipped;
        }
    }
}
