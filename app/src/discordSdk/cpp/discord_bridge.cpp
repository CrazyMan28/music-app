// JNI side of com.crazyman28.musicapp.presence.NativeDiscordBridge.
//
// Every entry point is called on the Kotlin transport's single SDK thread, and the SDK only invokes
// callbacks from inside discordpp::RunCallbacks(), which that same thread calls - so the JNIEnv of the
// call into native code is the one callbacks use, and no locking is needed.
//
// Nothing here logs tokens or authorization codes.

#define DISCORDPP_IMPLEMENTATION
#include "discordpp.h"

#include "utf.h"

#include <android/log.h>
#include <jni.h>

#include <memory>
#include <optional>
#include <string>
#include <cstdint>
#include <vector>

namespace {

constexpr const char* kTag = "DiscordPresence";

JavaVM* gVm = nullptr;
jobject gBridge = nullptr;  // global ref to the Kotlin NativeDiscordBridge
jmethodID gOnStatus = nullptr;
jmethodID gOnResult = nullptr;
std::shared_ptr<discordpp::Client> gClient;

JNIEnv* Env() {
    JNIEnv* env = nullptr;
    if (gVm == nullptr || gVm->GetEnv(reinterpret_cast<void**>(&env), JNI_VERSION_1_6) != JNI_OK) return nullptr;
    return env;
}

// JNI's *UTF* functions use Java's "modified UTF-8", which encodes emoji as surrogate pairs - not
// valid UTF-8 for the SDK, and rejected by CheckJNI in the other direction. Convert from and to
// UTF-16 by hand instead.
std::string ToString(JNIEnv* env, jstring value) {
    if (value == nullptr) return {};
    const jsize length = env->GetStringLength(value);
    const jchar* chars = env->GetStringChars(value, nullptr);
    if (chars == nullptr) return {};
    std::string out = musicapp::Utf16ToUtf8(reinterpret_cast<const char16_t*>(chars), static_cast<size_t>(length));
    env->ReleaseStringChars(value, chars);
    return out;
}

jstring ToJString(JNIEnv* env, const std::string& text) {
    std::u16string utf16 = musicapp::Utf8ToUtf16(text);
    return env->NewString(reinterpret_cast<const jchar*>(utf16.data()), static_cast<jsize>(utf16.size()));
}

std::optional<std::string> ToOptional(JNIEnv* env, jstring value) {
    if (value == nullptr) return std::nullopt;
    return ToString(env, value);
}

void ClearPendingException(JNIEnv* env) {
    if (env->ExceptionCheck()) {
        env->ExceptionDescribe();
        env->ExceptionClear();
    }
}

void Deliver(jlong id, bool ok, const std::vector<std::string>& values, const std::string& error) {
    JNIEnv* env = Env();
    if (env == nullptr || gBridge == nullptr) return;
    jobjectArray array = nullptr;
    if (!values.empty()) {
        jclass stringClass = env->FindClass("java/lang/String");
        array = env->NewObjectArray(static_cast<jsize>(values.size()), stringClass, nullptr);
        for (size_t i = 0; i < values.size(); ++i) {
            jstring item = ToJString(env, values[i]);
            env->SetObjectArrayElement(array, static_cast<jsize>(i), item);
            env->DeleteLocalRef(item);
        }
        env->DeleteLocalRef(stringClass);
    }
    jstring jerror = ok ? nullptr : ToJString(env, error.empty() ? "unknown error" : error);
    env->CallVoidMethod(gBridge, gOnResult, id, static_cast<jboolean>(ok), array, jerror);
    ClearPendingException(env);
    if (array != nullptr) env->DeleteLocalRef(array);
    if (jerror != nullptr) env->DeleteLocalRef(jerror);
}

// A failed call carries {"retryable"} when Discord says trying again later may work (network trouble,
// rate limits), so the app keeps the sign-in instead of throwing it away.
void DeliverFailure(jlong id, const discordpp::ClientResult& result) {
    std::vector<std::string> flags;
    if (result.Retryable()) flags.emplace_back("retryable");
    Deliver(id, false, flags, result.Error());
}

void DeliverResult(jlong id, const discordpp::ClientResult& result) {
    if (result.Successful()) {
        Deliver(id, true, {}, {});
    } else {
        DeliverFailure(id, result);
    }
}

discordpp::Client::TokenExchangeCallback TokenCallback(jlong id) {
    return [id](discordpp::ClientResult result, std::string accessToken, std::string refreshToken,
                discordpp::AuthorizationTokenType, int32_t expiresIn, std::string) {
        if (!result.Successful()) {
            DeliverFailure(id, result);
            return;
        }
        Deliver(id, true, {accessToken, refreshToken, std::to_string(expiresIn)}, {});
    };
}

}  // namespace

extern "C" {

JNIEXPORT jint JNI_OnLoad(JavaVM* vm, void*) {
    gVm = vm;
    return JNI_VERSION_1_6;
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeStart(JNIEnv* env, jobject self, jlong applicationId) {
    if (gBridge == nullptr) {
        gBridge = env->NewGlobalRef(self);
        jclass cls = env->GetObjectClass(self);
        gOnStatus = env->GetMethodID(cls, "onNativeStatus", "(ILjava/lang/String;)V");
        gOnResult = env->GetMethodID(cls, "onNativeResult", "(JZ[Ljava/lang/String;Ljava/lang/String;)V");
        env->DeleteLocalRef(cls);
    }
    gClient = std::make_shared<discordpp::Client>();
    gClient->SetApplicationId(static_cast<uint64_t>(applicationId));
    gClient->AddLogCallback(
        [](std::string message, discordpp::LoggingSeverity) {
            __android_log_print(ANDROID_LOG_DEBUG, kTag, "%s", message.c_str());
        },
        discordpp::LoggingSeverity::Warning);
    gClient->SetStatusChangedCallback([](discordpp::Client::Status status, discordpp::Client::Error error, int32_t) {
        JNIEnv* env = Env();
        if (env == nullptr || gBridge == nullptr) return;
        jstring jerror = nullptr;
        if (error != discordpp::Client::Error::None) {
            jerror = ToJString(env, discordpp::Client::ErrorToString(error));
        }
        env->CallVoidMethod(gBridge, gOnStatus, static_cast<jint>(status), jerror);
        ClearPendingException(env);
        if (jerror != nullptr) env->DeleteLocalRef(jerror);
    });
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeRunCallbacks(JNIEnv*, jobject) {
    discordpp::RunCallbacks();
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeAuthorize(JNIEnv*, jobject, jlong id, jlong applicationId) {
    if (!gClient) {
        Deliver(id, false, {}, "Discord isn't started");
        return;
    }
    auto verifier = gClient->CreateAuthorizationCodeVerifier();
    discordpp::AuthorizationArgs args;
    args.SetClientId(static_cast<uint64_t>(applicationId));
    args.SetScopes(discordpp::Client::GetDefaultPresenceScopes());
    args.SetCodeChallenge(verifier.Challenge());
    std::string codeVerifier = verifier.Verifier();
    gClient->Authorize(args, [id, codeVerifier](discordpp::ClientResult result, std::string code, std::string redirectUri) {
        if (!result.Successful()) {
            DeliverFailure(id, result);
            return;
        }
        Deliver(id, true, {code, redirectUri, codeVerifier}, {});
    });
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeGetToken(
    JNIEnv* env, jobject, jlong id, jlong applicationId, jstring code, jstring codeVerifier, jstring redirectUri) {
    if (!gClient) {
        Deliver(id, false, {}, "Discord isn't started");
        return;
    }
    gClient->GetToken(static_cast<uint64_t>(applicationId), ToString(env, code), ToString(env, codeVerifier),
                      ToString(env, redirectUri), TokenCallback(id));
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeRefreshToken(
    JNIEnv* env, jobject, jlong id, jlong applicationId, jstring refreshToken) {
    if (!gClient) {
        Deliver(id, false, {}, "Discord isn't started");
        return;
    }
    gClient->RefreshToken(static_cast<uint64_t>(applicationId), ToString(env, refreshToken), TokenCallback(id));
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeUpdateToken(JNIEnv* env, jobject, jlong id, jstring accessToken) {
    if (!gClient) {
        Deliver(id, false, {}, "Discord isn't started");
        return;
    }
    gClient->UpdateToken(discordpp::AuthorizationTokenType::Bearer, ToString(env, accessToken),
                         [id](discordpp::ClientResult result) { DeliverResult(id, result); });
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeConnect(JNIEnv*, jobject) {
    if (gClient) gClient->Connect();
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeDisconnect(JNIEnv*, jobject) {
    if (gClient) gClient->Disconnect();
}

JNIEXPORT jstring JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeCurrentUserName(JNIEnv* env, jobject) {
    if (!gClient) return nullptr;
    auto user = gClient->GetCurrentUserV2();
    if (!user) return nullptr;
    return ToJString(env, user->DisplayName());
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeUpdatePresence(
    JNIEnv* env, jobject, jlong id, jstring details, jstring state, jstring largeImage, jstring largeText,
    jstring smallImage, jstring smallText, jlong startMs, jlong endMs, jstring buttonLabel, jstring buttonUrl) {
    if (!gClient) {
        Deliver(id, false, {}, "Discord isn't started");
        return;
    }
    discordpp::Activity activity;
    activity.SetType(discordpp::ActivityTypes::Listening);
    activity.SetName("MusicApp");
    activity.SetStatusDisplayType(discordpp::StatusDisplayTypes::Details);
    activity.SetDetails(ToString(env, details));
    activity.SetState(ToString(env, state));

    discordpp::ActivityAssets assets;
    assets.SetLargeImage(ToString(env, largeImage));
    assets.SetLargeText(ToString(env, largeText));
    if (auto small = ToOptional(env, smallImage)) {
        assets.SetSmallImage(*small);
        assets.SetSmallText(ToOptional(env, smallText));
    }
    activity.SetAssets(assets);

    if (startMs > 0) {
        discordpp::ActivityTimestamps timestamps;
        timestamps.SetStart(static_cast<uint64_t>(startMs));
        if (endMs > 0) timestamps.SetEnd(static_cast<uint64_t>(endMs));
        activity.SetTimestamps(timestamps);
    }

    // "Listen on YouTube Music": opens the song for whoever looks at the profile (up to two allowed).
    auto label = ToOptional(env, buttonLabel);
    auto url = ToOptional(env, buttonUrl);
    if (label && url && !label->empty() && !url->empty()) {
        discordpp::ActivityButton button;
        button.SetLabel(*label);
        button.SetUrl(*url);
        activity.AddButton(button);
    }

    gClient->UpdateRichPresence(activity, [id](discordpp::ClientResult result) { DeliverResult(id, result); });
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeClearPresence(JNIEnv*, jobject) {
    if (gClient) gClient->ClearRichPresence();
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeRelease(JNIEnv*, jobject) {
    gClient.reset();
}

}  // extern "C"
