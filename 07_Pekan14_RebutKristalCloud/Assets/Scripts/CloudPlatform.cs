using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

// Utilitas platform untuk versi cloud gaming:
//  - membaca parameter URL (?room=KODE&name=Nama) saat game dibuka dari link,
//  - membuat link undangan yang langsung membawa teman masuk ke room,
//  - menyalin teks ke clipboard browser.
public static class CloudPlatform
{
    // Alamat permanen game di GitHub Pages (dipakai untuk link undangan dari versi desktop).
    public const string PublicUrl = "https://irvanfaturohman.github.io/rebut-kristal-cloud/";

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern void WebCopyToClipboard(string text);
    [DllImport("__Internal")] private static extern string WebUserAgent();
#endif

    public static bool IsWeb => Application.platform == RuntimePlatform.WebGLPlayer;

    private static Dictionary<string, string> query;

    // Parameter pada URL halaman (hanya berisi data saat berjalan di browser).
    public static string Query(string key)
    {
        if (query == null)
        {
            query = new Dictionary<string, string>();
            string url = Application.absoluteURL ?? "";
            int q = url.IndexOf('?');
            if (q >= 0)
            {
                string qs = url.Substring(q + 1);
                int hash = qs.IndexOf('#');
                if (hash >= 0) qs = qs.Substring(0, hash);
                foreach (var part in qs.Split('&'))
                {
                    if (part.Length == 0) continue;
                    int eq = part.IndexOf('=');
                    string k = Uri.UnescapeDataString(eq >= 0 ? part.Substring(0, eq) : part);
                    string v = eq >= 0 ? Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' ')) : "";
                    query[k] = v;
                }
            }
        }
        return query.TryGetValue(key, out var val) ? val : null;
    }

    public static string BaseUrl
    {
        get
        {
            if (!IsWeb) return PublicUrl;
            string url = Application.absoluteURL ?? PublicUrl;
            int q = url.IndexOfAny(new[] { '?', '#' });
            return q >= 0 ? url.Substring(0, q) : url;
        }
    }

    public static string InviteLink(string code) => $"{BaseUrl}?room={Uri.EscapeDataString(code)}";

    public static void Copy(string text)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        WebCopyToClipboard(text);
#else
        GUIUtility.systemCopyBuffer = text;
#endif
    }

    // Nama platform singkat untuk label pemain: 0 = PC, 1 = Browser, 2 = HP.
    public static byte PlatformCode
    {
        get
        {
            if (!IsWeb) return 0;
            return Application.isMobilePlatform ? (byte)2 : (byte)1;
        }
    }

    public static string PlatformName(byte code) => code switch
    {
        1 => "Browser",
        2 => "HP",
        _ => "PC",
    };

    public static string BrowserName()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        string ua = WebUserAgent() ?? "";
        string b = ua.Contains("Edg/") ? "Edge" : ua.Contains("Chrome/") ? "Chrome" :
                   ua.Contains("Firefox/") ? "Firefox" : ua.Contains("Safari/") ? "Safari" : "Browser";
        string os = ua.Contains("Android") ? "Android" : ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS" :
                    ua.Contains("Mac OS") ? "macOS" : ua.Contains("Windows") ? "Windows" : ua.Contains("Linux") ? "Linux" : "";
        return os.Length > 0 ? $"{b} di {os}" : b;
#else
        return SystemInfo.operatingSystem;
#endif
    }
}
