using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

// Menu koneksi (Host / Client / Server) dan HUD permainan berbasis OnGUI.
public class NetworkMenu : MonoBehaviour
{
    public static string LocalPlayerName = "Pemain";
    public static bool TypingText;
    public static GUIStyle LabelStyle;

    public string PlayerNameInput = "Pemain";
    public string IpInput = "127.0.0.1";
    public string PortInput = "7777";

    private string message = "";
    private float scale = 1f;
    private GUIStyle title, big, normal, small, button, field, box, center;
    private Texture2D panelTex;
    private string[] lanIps;

    private void Start()
    {
        var nm = NetworkManager.Singleton;
        nm.OnClientDisconnectCallback += OnDisconnected;
        nm.OnClientConnectedCallback += id =>
        {
            if (nm.IsServer && id != NetworkManager.ServerClientId)
                Debug.Log($"[Server] Client {id} terhubung. Total pemain: {nm.ConnectedClientsIds.Count}");
        };
        lanIps = GetLanIPv4();
    }

    private void OnDisconnected(ulong id)
    {
        var nm = NetworkManager.Singleton;
        if (nm.IsServer)
        {
            if (id != NetworkManager.ServerClientId)
                Debug.Log($"[Server] Client {id} terputus. Sisa pemain: {nm.ConnectedClientsIds.Count - 1}");
            return;
        }
        // Di sisi client: koneksi gagal atau diputus server.
        string reason = nm.DisconnectReason ?? "";
        if (reason.Contains("ClosedByRemote"))
            message = "Koneksi ditutup oleh host (room ditutup)";
        else if (reason.Contains("MaxConnectionAttempts") || reason.Contains("Timeout"))
            message = $"Host {IpInput}:{PortInput} tidak ditemukan / tidak merespons";
        else if (reason.Length == 0)
            message = $"Tidak dapat terhubung / terputus dari {IpInput}:{PortInput}";
        else
            message = "Terputus: " + reason;
        Debug.Log("[Client] " + message);
    }

    // ===== Memulai koneksi =====

    public bool Connect(string mode)
    {
        var nm = NetworkManager.Singleton;
        var utp = nm.GetComponent<UnityTransport>();
        if (!ushort.TryParse(PortInput, out ushort port)) { message = "Port tidak valid"; return false; }
        string ip = IpInput.Trim();
        if (mode == "client" && !IPAddress.TryParse(ip, out _)) { message = "Alamat IP tidak valid"; return false; }

        GUIUtility.keyboardControl = 0;
        LocalPlayerName = string.IsNullOrWhiteSpace(PlayerNameInput) ? "Pemain" : PlayerNameInput.Trim();
        // Host/Server mendengarkan di 0.0.0.0 agar dapat dihubungi dari komputer lain di LAN.
        utp.SetConnectionData(mode == "client" ? ip : "127.0.0.1", port, "0.0.0.0");
        nm.ConnectionApprovalCallback = GameManager.ApprovalCheck;

        bool ok = mode switch
        {
            "host" => nm.StartHost(),
            "server" => nm.StartServer(),
            _ => nm.StartClient(),
        };
        message = ok
            ? (mode == "client" ? $"Menghubungkan ke {ip}:{port}..." : $"{(mode == "host" ? "Host" : "Server")} aktif di port {port}")
            : "Gagal memulai (port mungkin sudah dipakai)";
        Debug.Log($"[Menu] {mode} -> {message}");
        lanIps = GetLanIPv4();
        return ok;
    }

    private static string[] GetLanIPv4()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString())
                .Where(a => !a.StartsWith("169.254"))
                .Distinct().ToArray();
        }
        catch { return new string[0]; }
    }

    // ===== Tampilan =====

    private void BuildStyles()
    {
        float s = Mathf.Max(0.75f, Screen.height / 720f);
        if (title != null && Mathf.Approximately(s, scale)) return;
        scale = s;
        panelTex = new Texture2D(1, 1);
        panelTex.SetPixel(0, 0, new Color(0.05f, 0.08f, 0.12f, 0.82f));
        panelTex.Apply();

        GUIStyle Make(GUIStyle baseStyle, int size, FontStyle fs = FontStyle.Normal,
                      TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var st = new GUIStyle(baseStyle) { fontSize = Mathf.RoundToInt(size * s), fontStyle = fs, alignment = anchor, richText = true };
            st.normal.textColor = Color.white;
            return st;
        }
        title = Make(GUI.skin.label, 34, FontStyle.Bold, TextAnchor.MiddleCenter);
        big = Make(GUI.skin.label, 40, FontStyle.Bold, TextAnchor.MiddleCenter);
        normal = Make(GUI.skin.label, 17);
        small = Make(GUI.skin.label, 14);
        center = Make(GUI.skin.label, 20, FontStyle.Bold, TextAnchor.MiddleCenter);
        button = Make(GUI.skin.button, 17, FontStyle.Bold, TextAnchor.MiddleCenter);
        field = Make(GUI.skin.textField, 17);
        field.normal.textColor = field.focused.textColor = Color.white;
        box = new GUIStyle(GUI.skin.box) { padding = new RectOffset(14, 14, 10, 10) };
        box.normal.background = panelTex;
        LabelStyle = Make(GUI.skin.label, 15, FontStyle.Bold, TextAnchor.LowerCenter);
    }

    private float S(float v) => v * scale;

    private void OnGUI()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return;
        BuildStyles();

        if (!nm.IsListening) DrawMainMenu();
        else DrawSessionPanel(nm);

        var gm = GameManager.Instance;
        if (nm.IsListening && gm != null && gm.IsSpawned) DrawHud(nm, gm);

        TypingText = !nm.IsListening && GUIUtility.keyboardControl != 0;
    }

    private void DrawMainMenu()
    {
        float w = S(440), h = S(470);
        GUILayout.BeginArea(new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h), box);
        GUILayout.Label("REBUT KRISTAL", title);
        GUILayout.Label("Game multiplayer LAN · 60 detik", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter });
        GUILayout.Space(S(10));
        GUILayout.Label("Nama pemain", small);
        PlayerNameInput = GUILayout.TextField(PlayerNameInput, 16, field, GUILayout.Height(S(30)));
        GUILayout.Label("IP host (untuk client)", small);
        IpInput = GUILayout.TextField(IpInput, 40, field, GUILayout.Height(S(30)));
        GUILayout.Label("Port", small);
        PortInput = GUILayout.TextField(PortInput, 5, field, GUILayout.Height(S(30)));
        GUILayout.Space(S(10));
        if (GUILayout.Button("Buat Room (Host)", button, GUILayout.Height(S(38)))) Connect("host");
        if (GUILayout.Button("Gabung (Client)", button, GUILayout.Height(S(38)))) Connect("client");
        if (GUILayout.Button("Server Saja", button, GUILayout.Height(S(32)))) Connect("server");
        GUILayout.Label(message, new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, wordWrap = true });
        GUILayout.EndArea();
    }

    private void DrawSessionPanel(NetworkManager nm)
    {
        var gm = GameManager.Instance;
        string mode = nm.IsHost ? "Host" : nm.IsServer ? "Server" : "Client";
        float w = S(300);
        GUILayout.BeginArea(new Rect(S(10), S(10), w, Screen.height));
        GUILayout.BeginVertical(box);
        GUILayout.Label($"<b>Mode:</b> {mode}", normal);

        if (nm.IsServer)
        {
            var port = nm.GetComponent<UnityTransport>().ConnectionData.Port;
            GUILayout.Label($"<b>IP LAN:</b> {(lanIps.Length > 0 ? string.Join(", ", lanIps) : "-")}", small);
            GUILayout.Label($"<b>Port:</b> {port}   <b>Pemain:</b> {PlayerController.All.Count}", small);
        }
        else if (!nm.IsConnectedClient)
        {
            GUILayout.Label($"Menghubungkan ke {IpInput}:{PortInput}...", small);
        }
        else
        {
            GUILayout.Label($"<b>Server:</b> {IpInput}:{PortInput}", small);
            GUILayout.Label($"<b>Pemain:</b> {PlayerController.All.Count}   <b>RTT:</b> {Rtt(nm)} ms", small);
        }

        if (nm.IsServer && gm != null && gm.IsSpawned &&
            (gm.State.Value == GameState.Lobby || gm.State.Value == GameState.Finished))
        {
            string label = gm.State.Value == GameState.Lobby ? "Mulai Ronde" : "Main Lagi";
            if (GUILayout.Button(label, button, GUILayout.Height(S(36)))) gm.ServerStartRound();
        }
        else if (!nm.IsServer && gm != null && gm.IsSpawned &&
                 (gm.State.Value == GameState.Lobby || gm.State.Value == GameState.Finished))
        {
            GUILayout.Label("Menunggu host memulai ronde...", small);
        }

        if (GUILayout.Button(nm.IsServer ? "Tutup Room" : "Keluar", button, GUILayout.Height(S(30))))
        {
            nm.Shutdown();
            message = "Sesi dihentikan";
        }
        GUILayout.Space(S(6));
        GUILayout.Label("Gerak: WASD / tombol panah", small);
        GUILayout.Label("<color=#7fd3ff>Kristal +1</color>  <color=#ffd54a>Emas +3</color>  <color=#ff6b6b>Bom −2</color>", small);
        GUILayout.EndVertical();
        GUILayout.EndArea();
    }

    private static string Rtt(NetworkManager nm)
    {
        try
        {
            return nm.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId).ToString();
        }
        catch { return "-"; }
    }

    private void DrawHud(NetworkManager nm, GameManager gm)
    {
        // Timer di tengah atas.
        float tw = S(320);
        var timerRect = new Rect((Screen.width - tw) / 2f, S(10), tw, S(84));
        GUI.Box(timerRect, GUIContent.none, box);
        string stateText; string timeText;
        float t = gm.TimeLeft;
        switch (gm.State.Value)
        {
            case GameState.Countdown:
                stateText = $"Ronde {gm.Round.Value} · Bersiap"; timeText = Mathf.CeilToInt(t).ToString(); break;
            case GameState.Playing:
                stateText = $"Ronde {gm.Round.Value} · Kumpulkan kristal!";
                int sec = Mathf.CeilToInt(t);
                timeText = (sec <= 10 ? "<color=#ff6b6b>" : "") + $"{sec / 60}:{sec % 60:00}" + (sec <= 10 ? "</color>" : "");
                break;
            case GameState.Finished:
                stateText = $"Ronde {gm.Round.Value} selesai"; timeText = "0:00"; break;
            default:
                stateText = "Lobi · menunggu ronde"; timeText = "1:00"; break;
        }
        GUI.Label(new Rect(timerRect.x, timerRect.y + S(4), tw, S(46)), timeText, big);
        GUI.Label(new Rect(timerRect.x, timerRect.y + S(50), tw, S(28)), stateText,
                  new GUIStyle(small) { alignment = TextAnchor.MiddleCenter });

        // Papan skor di kanan atas.
        var ranking = PlayerController.All.OrderByDescending(p => p.Score.Value).ThenBy(p => p.OwnerClientId).ToList();
        float sw = S(270);
        float sh = S(46) + S(26) * Mathf.Max(1, ranking.Count);
        GUILayout.BeginArea(new Rect(Screen.width - sw - S(10), S(10), sw, sh), box);
        GUILayout.Label("<b>Papan Skor</b>", normal);
        for (int i = 0; i < ranking.Count; i++)
        {
            var p = ranking[i];
            string hex = ColorUtility.ToHtmlStringRGB(p.PlayerColor);
            string me = p.IsOwner ? " (Anda)" : "";
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{i + 1}. <color=#{hex}>■</color> {p.DisplayName}{me}", small);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"<b>{p.Score.Value}</b>", small);
            GUILayout.EndHorizontal();
        }
        GUILayout.EndArea();

        // Riwayat kejadian di kiri bawah.
        float fy = Screen.height - S(10) - S(24) * gm.Feed.Count;
        foreach (var (text, color, time) in gm.Feed)
        {
            var old = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, Mathf.Clamp01(1.5f - (Time.time - time) / 6f) + 0.25f);
            GUI.Label(new Rect(S(14), fy, S(600), S(24)), text, small);
            GUI.color = old;
            fy += S(24);
        }

        // Hitung mundur besar dan panel hasil.
        if (gm.State.Value == GameState.Countdown)
        {
            var huge = new GUIStyle(big) { fontSize = Mathf.RoundToInt(110 * scale) };
            GUI.Label(new Rect(0, Screen.height / 2f - S(80), Screen.width, S(160)),
                      Mathf.Max(1, Mathf.CeilToInt(t)).ToString(), huge);
        }
        else if (gm.State.Value == GameState.Finished)
        {
            float w = S(520), h = S(120) + S(30) * ranking.Count;
            GUILayout.BeginArea(new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h), box);
            GUILayout.Label("WAKTU HABIS!", title);
            GUILayout.Label(gm.ResultText.Value.ToString(), center);
            GUILayout.Space(S(6));
            for (int i = 0; i < ranking.Count; i++)
            {
                var p = ranking[i];
                string hex = ColorUtility.ToHtmlStringRGB(p.PlayerColor);
                GUILayout.Label($"{i + 1}.  <color=#{hex}>{p.DisplayName}</color>{(p.IsOwner ? " (Anda)" : "")}  —  {p.Score.Value} poin",
                                new GUIStyle(normal) { alignment = TextAnchor.MiddleCenter });
            }
            GUILayout.EndArea();
        }
    }
}
