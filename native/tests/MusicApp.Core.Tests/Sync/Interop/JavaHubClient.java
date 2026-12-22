// The JVM side of the sync interop test: a client like the phone's (JDK TLS, the Kotlin
// syncprotocol's PinnedTls and SyncJson) driven against a hub, printing what it saw as key=value
// lines. Run as a single-file program with the relay's lib folder on the classpath:
//   java -cp 'relay/build/install/musicapp-relay/lib/*' JavaHubClient.java <baseUrl> <fingerprint> <pairing token>
import com.crazyman28.musicapp.sync.protocol.*;
import java.net.URI;
import java.net.http.*;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.time.Duration;
import javax.net.ssl.*;
import kotlinx.serialization.json.Json;

public class JavaHubClient {
    public static void main(String[] args) throws Exception {
        String base = args[0], fingerprint = args[1], code = args[2];
        SSLContext tls = SSLContext.getInstance("TLS");
        tls.init(null, new TrustManager[] { PinnedTls.INSTANCE.trustManager(fingerprint) }, new SecureRandom());
        HttpClient http = HttpClient.newBuilder().sslContext(tls).proxy(HttpClient.Builder.NO_PROXY)
            .version(HttpClient.Version.HTTP_1_1).connectTimeout(Duration.ofSeconds(10)).build();
        Json json = RecordsKt.getSyncJson();

        HubInfo info = json.decodeFromString(HubInfo.Companion.serializer(), send(http, get(base + "/v1/info")).body());
        System.out.println("info.hubId=" + info.getHubId());
        System.out.println("info.kind=" + info.getKind());
        System.out.println("info.name=" + info.getName());

        String pairBody = json.encodeToString(PairRequest.Companion.serializer(), new PairRequest(code, "Java phone", "android"));
        HttpResponse<String> paired = send(http, HttpRequest.newBuilder(URI.create(base + "/v1/pair")).header("Content-Type", "application/json")
            .POST(HttpRequest.BodyPublishers.ofString(pairBody)).build());
        System.out.println("pair.status=" + paired.statusCode());
        PairResponse device = json.decodeFromString(PairResponse.Companion.serializer(), paired.body());
        String auth = "Bearer " + device.getDeviceToken();

        byte[] audio = new byte[70_000];
        for (int i = 0; i < audio.length; i++) audio[i] = (byte) (i % 241);
        String sha = hex(MessageDigest.getInstance("SHA-256").digest(audio));
        String push = "{\"records\":[{\"type\":\"song\",\"key\":\"jAvAjAvAjAv\",\"modifiedAt\":" + System.currentTimeMillis()
            + ",\"deviceId\":\"x\",\"fields\":{\"title\":\"Caf\\u00e9 \u266b\",\"audio\":{\"ext\":\"m4a\",\"bytes\":" + audio.length + ",\"sha256\":\"" + sha + "\"}}}]}";
        HttpResponse<String> pushed = send(http, HttpRequest.newBuilder(URI.create(base + "/v1/changes")).header("Authorization", auth)
            .header("Content-Type", "application/json").POST(HttpRequest.BodyPublishers.ofString(push)).build());
        PushResponse pushResponse = json.decodeFromString(PushResponse.Companion.serializer(), pushed.body());
        System.out.println("push.status=" + pushResponse.getResults().get(0).getStatus());
        System.out.println("push.needBlobs=" + String.join(",", pushResponse.getNeedBlobs()));

        HttpResponse<String> put = send(http, HttpRequest.newBuilder(URI.create(base + "/v1/blobs/jAvAjAvAjAv.m4a")).header("Authorization", auth)
            .header("X-Content-SHA256", sha).PUT(HttpRequest.BodyPublishers.ofByteArray(audio)).build());
        System.out.println("put.status=" + put.statusCode());
        HttpResponse<byte[]> range = http.send(HttpRequest.newBuilder(URI.create(base + "/v1/blobs/jAvAjAvAjAv.m4a")).header("Authorization", auth)
            .header("Range", "bytes=1000-").GET().build(), HttpResponse.BodyHandlers.ofByteArray());
        System.out.println("range.status=" + range.statusCode());
        System.out.println("range.ok=" + java.util.Arrays.equals(range.body(), java.util.Arrays.copyOfRange(audio, 1000, audio.length)));

        HttpResponse<String> changes = send(http, HttpRequest.newBuilder(URI.create(base + "/v1/changes?since=0&limit=500")).header("Authorization", auth).GET().build());
        ChangesResponse all = json.decodeFromString(ChangesResponse.Companion.serializer(), changes.body());
        for (SyncRecord r : all.getRecords()) {
            System.out.println("record=" + r.getType() + "|" + r.getKey() + "|" + r.getFields().toString());
        }
        HttpResponse<String> unauth = send(http, HttpRequest.newBuilder(URI.create(base + "/v1/changes")).GET().build());
        System.out.println("unauth.status=" + unauth.statusCode());
        System.out.println("done=true");
    }

    static HttpRequest get(String url) { return HttpRequest.newBuilder(URI.create(url)).GET().build(); }

    static HttpResponse<String> send(HttpClient http, HttpRequest request) throws Exception {
        return http.send(request, HttpResponse.BodyHandlers.ofString());
    }

    static String hex(byte[] bytes) {
        StringBuilder sb = new StringBuilder();
        for (byte b : bytes) sb.append(String.format("%02x", b));
        return sb.toString();
    }
}
