# NewPipeExtractor uses Rhino (JS interpreter) reflectively; keep it intact.
-keep class org.mozilla.javascript.** { *; }
-dontwarn org.mozilla.javascript.**

# kotlinx.serialization
-keepattributes *Annotation*, InnerClasses
-dontnote kotlinx.serialization.AnnotationsKt
-keepclassmembers class kotlinx.serialization.json.** {
    *** Companion;
}
-keepclasseswithmembers class **$$serializer {
    *** INSTANCE;
}

# MediaPipe LLM Inference (on-device AI): the native engine calls back into these classes by name.
-keep class com.google.mediapipe.** { *; }
-keep class com.google.protobuf.** { *; }
-dontwarn com.google.mediapipe.**
-dontwarn com.google.protobuf.**

# Discord Social SDK (only in builds given the SDK): the native bridge calls back into
# NativeDiscordBridge by name, and the SDK's own Java classes are reached from native code.
-keep class com.crazyman28.musicapp.presence.NativeDiscordBridge { *; }
-keep class com.discord.** { *; }
-dontwarn com.discord.**
