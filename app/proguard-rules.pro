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
