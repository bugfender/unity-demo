using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Enables Bugfender network logging (capture + obfuscation) and fires modest
/// instrumented HTTP requests from gameplay events — no always-on OnGUI overlay.
/// </summary>
[DefaultExecutionOrder(100)]
public class BugfenderNetworkDemo : MonoBehaviour
{
    /// <summary>Bugfender app key used by this demo (also in Resources/bugfender_app_key.txt).</summary>
    public const string AppKey = "vM7AAw0rVhRg3CRyYAalZaBY8u64jl58";

    /// <summary>
    /// When true, points the Bugfender SDK at a local stack.
    /// Set to false for production hosts.
    /// </summary>
    public const bool UseLocalBugfender = true;

    /// <summary>
    /// Android emulator → host loopback. Physical Android / iOS → machine LAN IP.
    /// </summary>
    public static string BugfenderHost
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return "10.0.2.2";
#else
            return "192.168.70.107";
#endif
        }
    }

    private static BugfenderNetworkDemo _instance;
    private bool _configured;

    private static readonly Regex PasswordRedact = new Regex(
        "\"password\"\\s*:\\s*\"[^\"]*\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// httpbin (and similar) echo bodies often embed the original JSON inside a quoted
    /// <c>data</c> string with escaped quotes: <c>\"password\":\"…\"</c>.
    /// </summary>
    private static readonly Regex EscapedPasswordRedact = new Regex(
        "\\\\\"password\\\\\"\\s*:\\s*\\\\\"[^\\\\\"]*\\\\\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Echoed request headers inside JSON response bodies (e.g. httpbin <c>headers.Authorization</c>).
    /// </summary>
    private static readonly Regex AuthorizationInBodyRedact = new Regex(
        "\"Authorization\"\\s*:\\s*\"[^\"]*\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex EscapedAuthorizationInBodyRedact = new Regex(
        "\\\\\"Authorization\\\\\"\\s*:\\s*\\\\\"[^\\\\\"]*\\\\\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Ensure a single DontDestroyOnLoad instance exists (survives menu → game scene).
    /// </summary>
    public static BugfenderNetworkDemo EnsureExists()
    {
        if (_instance != null)
        {
            return _instance;
        }

        var existing = FindFirstObjectByType<BugfenderNetworkDemo>();
        if (existing != null)
        {
            _instance = existing;
            DontDestroyOnLoad(existing.gameObject);
            return _instance;
        }

        var go = new GameObject("BugfenderNetworkDemo");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<BugfenderNetworkDemo>();
        return _instance;
    }

    /// <summary>
    /// Apply app key (and optional local API/base URLs) on the Bugfender component before its Start() init.
    /// Call from an Awake that runs before Bugfender.Start (this type uses order 100 for Start only).
    /// </summary>
    public static void ApplyLocalUrlsIfNeeded()
    {
        var bf = FindFirstObjectByType<Bugfender>();
        if (bf == null)
        {
            return;
        }

        bf.APP_KEY = AppKey;

        if (!UseLocalBugfender)
        {
            return;
        }

        var host = BugfenderHost;
        bf.API_URL = "http://" + host + ":3100/";
        bf.BASE_URL = "https://" + host + ":3000/";
        Debug.Log("[BF] Local Bugfender URLs: api=" + bf.API_URL + " base=" + bf.BASE_URL);
    }

    /// <summary>
    /// Fire one obfuscated instrumented POST for a gameplay event (e.g. push-to-start, score, game-over).
    /// </summary>
    public static void FireForGameplayEvent(string eventName, int score = -1)
    {
        var demo = EnsureExists();
        demo.StartCoroutine(demo.SendGameplayNetworkRequestCoroutine(eventName, score));
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;
        DontDestroyOnLoad(gameObject);
        ApplyLocalUrlsIfNeeded();
    }

    private void OnDestroy()
    {
        if (_instance == this)
        {
            _instance = null;
        }
    }

    private void Start()
    {
        ConfigureNetworkLogging();
    }

    public void ConfigureNetworkLogging()
    {
        Bugfender.SetNetworkLoggingEnabled(true);
        Bugfender.SetNetworkLoggingCaptureBodies(true);
        Bugfender.SetNetworkLoggingCaptureErrorResponseBodies(false);
        Bugfender.SetNetworkLoggingURLFilter(null, null);
        Bugfender.SetNetworkLoggingMaxRequestsPerMinute(null);

        Bugfender.SetNetworkLoggingRequestObfuscationHandler((url, headers, body) =>
        {
            var safeHeaders = headers != null
                ? new Dictionary<string, string>(headers)
                : new Dictionary<string, string>();

            RedactHeader(safeHeaders, "Authorization");
            var safeBody = RedactSensitiveBody(body);
            return new NetworkRequestData(url, safeHeaders, safeBody);
        });

        Bugfender.SetNetworkLoggingResponseObfuscationHandler((headers, body) =>
        {
            var safeHeaders = headers != null
                ? new Dictionary<string, string>(headers)
                : new Dictionary<string, string>();

            RedactHeader(safeHeaders, "Authorization");
            RedactHeader(safeHeaders, "Set-Cookie");

            var safeBody = RedactSensitiveBody(body);
            return new NetworkResponseData(safeHeaders, safeBody);
        });

        if (!_configured)
        {
            Debug.Log("[BF] Network logging configured (bodies on, obfuscation handlers set)");
            _configured = true;
        }
    }

    private IEnumerator SendGameplayNetworkRequestCoroutine(string eventName, int score)
    {
        ConfigureNetworkLogging();

        var body = score >= 0
            ? "{\"event\":\"" + eventName + "\",\"score\":" + score + ",\"user\":\"unity\",\"password\":\"uwr-secret\"}"
            : "{\"event\":\"" + eventName + "\",\"user\":\"unity\",\"password\":\"uwr-secret\"}";

        // httpbin echoes request headers/body in the response — verifies response obfuscation.
        const string url = "https://httpbin.org/post";
        var headers = new Dictionary<string, string>
        {
            { "Authorization", "Bearer uwr-token" },
            { "Content-Type", "application/json" },
        };

        // UnityWebRequest path (primary demo traffic for Network tab checks).
        var uwr = BugfenderUnityWebRequest.PostJson(url, body);
        uwr.SetRequestHeader("Authorization", "Bearer uwr-token");
        yield return BugfenderUnityWebRequest.Send(uwr, body, headers);
        uwr.Dispose();

        // Also exercise HttpClient + BugfenderHttpMessageHandler.
        var task = SendWithHttpClientAsync(url, HttpMethod.Post, body, headers);
        yield return AwaitTask(task);

        // Flush so bf_network entries show up promptly in the dashboard / Network tab.
        Bugfender.ForceSendOnce();

        // Intentionally silent on success/failure — real traffic is the bf_network log.
        // Do not spam a NetworkDemo tag (that was mistaken for network logging).
        if (task.IsFaulted)
        {
            var msg = task.Exception != null
                ? task.Exception.GetBaseException().Message
                : "request failed";
            Debug.LogWarning("[BF] Gameplay network (" + eventName + ") failed: " + msg);
        }
    }

    private static void RedactHeader(IDictionary<string, string> headers, string name)
    {
        if (headers == null || string.IsNullOrEmpty(name))
        {
            return;
        }

        // Emit lowercases header keys before calling handlers; still check both casings.
        if (headers.ContainsKey(name))
        {
            headers[name] = "***REDACTED***";
        }

        var lower = name.ToLowerInvariant();
        if (!string.Equals(name, lower, StringComparison.Ordinal) && headers.ContainsKey(lower))
        {
            headers[lower] = "***REDACTED***";
        }
    }

    private static string RedactSensitiveBody(string body)
    {
        if (body == null)
        {
            return null;
        }

        var safe = PasswordRedact.Replace(body, "\"password\":\"***REDACTED***\"");
        safe = EscapedPasswordRedact.Replace(safe, "\\\"password\\\":\\\"***REDACTED***\\\"");
        safe = AuthorizationInBodyRedact.Replace(safe, "\"Authorization\":\"***REDACTED***\"");
        safe = EscapedAuthorizationInBodyRedact.Replace(safe, "\\\"Authorization\\\":\\\"***REDACTED***\\\"");
        return safe;
    }

    private static IEnumerator AwaitTask(Task task)
    {
        while (!task.IsCompleted)
        {
            yield return null;
        }
    }

    private static async Task<int> SendWithHttpClientAsync(
        string url,
        HttpMethod method,
        string body,
        IDictionary<string, string> headers)
    {
        using (var client = new HttpClient(new BugfenderHttpMessageHandler()))
        {
            using (var request = new HttpRequestMessage(method, url))
            {
                if (headers != null)
                {
                    foreach (var pair in headers)
                    {
                        // Content-Type belongs on HttpContent, not request.Headers.
                        if (string.Equals(pair.Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        request.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
                    }
                }

                if (body != null)
                {
                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                }

                using (var response = await client.SendAsync(request).ConfigureAwait(false))
                {
                    return (int)response.StatusCode;
                }
            }
        }
    }
}
