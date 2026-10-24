# Called by Unity AndroidJavaClass and Android's activity launcher.
-keep class com.albumdream.photos.AlbumDreamPhotoPicker { public *; }
-keepclassmembers class com.unity3d.player.UnityPlayer {
    public static void UnitySendMessage(java.lang.String, java.lang.String, java.lang.String);
}
