// JNI side of com.crazyman28.musicapp.presence.NativeDiscordBridge.
//
// Every entry point is called on the Kotlin transport's single SDK thread, and the SDK only invokes
// callbacks from inside discordpp::RunCallbacks(), which that same thread calls - so the JNIEnv of the
// call into native code is the one callbacks use, and no locking is needed.
//
// Nothing here logs tokens or authorization codes.

#define DISCORDPP_IMPLEMENTATION
#include "discordpp.h"

#include <android/log.h>
#include <jni.h>

#include <memory>
#include <optional>
#include <string>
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

std::string ToString(JNIEnv* env, jstring value) {
    if (value == nullptr) return {};
    const char* chars = env->GetStringUTFChars(value, nullptr);
    std::string out(chars != nullptr ? chars : "");
    if (chars != nullptr) env->ReleaseStringUTFChars(value, chars);
    return out;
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
    if (ok) {
        jclass stringClass = env->FindClass("java/lang/String");
        array = env->NewObjectArray(static_cast<jsize>(values.size()), stringClass, nullptr);
        for (size_t i = 0; i < values.size(); ++i) {
            jstring item = env->NewStringUTF(values[i].c_str());
            env->SetObjectArrayElement(array, static_cast<jsize>(i), item);
            env->DeleteLocalRef(item);
        }
        env->DeleteLocalRef(stringClass);
    }
    jstring jerror = ok ? nullptr : env->NewStringUTF(error.empty() ? "unknown error" : error.c_str());
    env->CallVoidMethod(gBridge, gOnResult, id, static_cast<jboolean>(ok), array, jerror);
    ClearPendingException(env);
    if (array != nullptr) env->DeleteLocalRef(array);
    if (jerror != nullptr) env->DeleteLocalRef(jerror);
}

void DeliverResult(jlong id, const discordpp::ClientResult& result) {
    Deliver(id, result.Successful(), {}, result.Error());
}

discordpp::Client::TokenExchangeCallback TokenCallback(jlong id) {
    return [id](discordpp::ClientResult result, std::string accessToken, std::string refreshToken,
                discordpp::AuthorizationTokenType, int32_t expiresIn, std::string) {
        if (!result.Successful()) {
            Deliver(id, false, {}, result.Error());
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
            jerror = env->NewStringUTF(discordpp::Client::ErrorToString(error).c_str());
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
            Deliver(id, false, {}, result.Error());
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
    return env->NewStringUTF(user->DisplayName().c_str());
}

JNIEXPORT void JNICALL
Java_com_crazyman28_musicapp_presence_NativeDiscordBridge_nativeUpdatePresence(
    JNIEnv* env, jobject, jlong id, jstring details, jstring state, jstring largeImage, jstring largeText,
    jstring smallImage, jstring smallText, jlong startMs, jlong endMs) {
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
