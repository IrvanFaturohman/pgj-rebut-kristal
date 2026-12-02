using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

// Menu koneksi (Online lewat Relay WSS / LAN) dan HUD permainan berbasis OnGUI.
// Versi cloud: bisa dibuka dari browser, mendukung link undangan dan papan peringkat global.
public class NetworkMenu : MonoBehaviour
{
    public static string LocalPlayerName = "Pemain";
    public static bool TypingText;
    public static GUIStyle LabelStyle, BubbleStyle;
    public static float UiScale = 1f;

    public string PlayerNameInput = "Pemain";
    public string IpInput = "127.0.0.1";
    public string PortInput = "7777";
    public string CodeInput = "";
    public int Tab;                 // 0 = Online, 1 = LAN
    public bool LanSession;         // sesi yang sedang berjalan memakai LAN

    public string Message => message;
    private string message = "";
    private GUIStyle title, big, normal, small, button, tabOn, tabOff, field, box, center, smallCenter, accent;
    private Texture2D panelTex, accentTex, barBg, barFg;
    private string[] lanIps = new string[0];
    private Vector3 camPlayPos;
    private Quaternion camPlayRot;
    private bool wasListening;

    private OnlineSession Online => OnlineSession.Instance;

    private void Awake()
    {
        // Frame rate stabil walau jendela tidak aktif, agar respons jaringan tidak tertunda.
        QualitySettings.vSyncCount = 0;
        // Di browser biarkan requestAnimationFrame yang mengatur frame (-1).
        Application.targetFrameRate = CloudPlatform.IsWeb ? -1 : 60;
        Application.runInBackground = true;
    }

    public static string RttText()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening || nm.IsServer) return "-";
        return Rtt(nm);
    }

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
        var cam = Camera.main;
        camPlayPos = cam.transform.position;
        camPlayRot = cam.transform.rotation;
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
        // Di sisi client: koneksi ditolak, gagal, atau diputus host.
        string reason = nm.DisconnectReason ?? "";
        if (reason.Contains("Room penuh") || reason.Contains("Pertandingan"))
            message = "Ditolak host: " + reason;
        else if (reason.Contains("ClosedByRemote"))
            message = "Koneksi ditutup oleh host (room ditutup)";
        else if (reason.Contains("MaxConnectionAttempts") || reason.Contains("Timeout"))
            message = LanSession ? $"Host {IpInput}:{PortInput} tidak merespons" : "Host tidak merespons";
        else if (reason.Length == 0)
            message = "Terputus dari host";
        else
            message = "Terputus: " + reason;
        Debug.Log("[Client] " + message);
    }

    // ===== Mode LAN (UDP langsung, sama seperti Pekan 12) =====

    public bool ConnectLan(string mode)
    {
        var nm = NetworkManager.Singleton;
        var utp = nm.GetComponent<UnityTransport>();
        if (!ushort.TryParse(PortInput, out ushort port)) { message = "Port tidak valid"; return false; }
        string ip = IpInput.Trim();
        if (mode == "client" && !IPAddress.TryParse(ip, out _)) { message = "Alamat IP tidak valid"; return false; }

        ApplyName();
        utp.UseWebSockets = false;
        utp.UseEncryption = false;
        utp.SetConnectionData(mode == "client" ? ip : "127.0.0.1", port, "0.0.0.0");
        nm.ConnectionApprovalCallback = GameManager.ApprovalCheck;
        LanSession = true;
        bool ok = mode == "host" ? nm.StartHost() : nm.StartClient();
        message = ok ? (mode == "client" ? $"Menghubungkan ke {ip}:{port}..." : $"Host LAN aktif di port {port}")
                     : "Gagal memulai (port mungkin sudah dipakai)";
        Debug.Log($"[Menu] LAN {mode} -> {message}");
        lanIps = GetLanIPv4();
        return ok;
    }

    // ===== Mode Online (Relay + Lobby) =====

    public void OnlineAction(string action, string arg = null, string arg2 = null)
    {
        if (Online == null) return;
        ApplyName();
        LanSession = false;
        message = "";
        switch (action)
        {
            case "create": Online.CreateRoom(); break;
            case "join": Online.JoinRoom(arg ?? CodeInput); break;
            case "joinId": Online.JoinRoomById(arg, arg2); break;
            case "quick": Online.QuickMatch(); break;
        }
    }

    private void ApplyName()
    {
        GUIUtility.keyboardControl = 0;
        LocalPlayerName = string.IsNullOrWhiteSpace(PlayerNameInput) ? "Pemain" : PlayerNameInput.Trim();
    }

    public void Leave()
    {
        var nm = NetworkManager.Singleton;
        if (Online != null && Online.InSession) Online.Leave();
        else nm.Shutdown();
        message = nm.IsServer ? "Room ditutup" : "Keluar dari room";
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

    // ===== Kamera: berputar pelan di menu, tetap saat bermain =====

    private bool autoJoinDone;

    private void Update()
    {
        // Dibuka dari link undangan (?room=KODE): otomatis bergabung setelah login online berhasil.
        if (autoJoinDone || Online == null || !Online.Ready) return;
        autoJoinDone = true;
        string n = CloudPlatform.Query("name");
        if (!string.IsNullOrEmpty(n)) PlayerNameInput = n.Length > 16 ? n.Substring(0, 16) : n;
        string room = CloudPlatform.Query("room");
        if (!string.IsNullOrEmpty(room) && CloudPlatform.Query("autodemo") == null)
        {
            CodeInput = room.ToUpperInvariant();
            message = $"Membuka link undangan room {CodeInput}...";
            OnlineAction("join", CodeInput);
        }
    }

    private void LateUpdate()
    {
        var nm = NetworkManager.Singleton;
        var cam = Camera.main;
        if (nm == null || cam == null) return;
        bool listening = nm.IsListening;
        if (!listening)
        {
            float a = Time.time * 8f;
            var pos = Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 16f, -20f);
            cam.transform.position = pos;
            cam.transform.LookAt(new Vector3(0f, 0f, 0f));
        }
        else if (!wasListening)
        {
            cam.transform.SetPositionAndRotation(camPlayPos, camPlayRot);
            Fx.Instance?.SetCameraBase(camPlayPos);
        }
        wasListening = listening;
    }

    // ===== Tampilan =====

    private float lastScale = -1f;

    private static Texture2D Tex(Color c)
    {
        var t = new Texture2D(1, 1);
        t.SetPixel(0, 0, c);
        t.Apply();
        return t;
    }

    private void BuildStyles()
    {
        float s = Mathf.Max(0.75f, Screen.height / 720f);
        if (title != null && Mathf.Approximately(s, lastScale)) return;
        lastScale = UiScale = s;
        panelTex = Tex(new Color(0.04f, 0.07f, 0.12f, 0.94f));
        accentTex = Tex(new Color(0.16f, 0.55f, 0.95f, 1f));
        barBg = Tex(new Color(1f, 1f, 1f, 0.15f));
        barFg = Tex(new Color(0.45f, 0.85f, 1f, 0.95f));

        GUIStyle Make(GUIStyle baseStyle, int size, FontStyle fs = FontStyle.Normal,
                      TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var st = new GUIStyle(baseStyle) { fontSize = Mathf.RoundToInt(size * s), fontStyle = fs, alignment = anchor, richText = true };
            st.normal.textColor = Color.white;
            return st;
        }
        title = Make(GUI.skin.label, 34, FontStyle.Bold, TextAnchor.MiddleCenter);
        title.normal.textColor = new Color(0.55f, 0.88f, 1f);
        big = Make(GUI.skin.label, 40, FontStyle.Bold, TextAnchor.MiddleCenter);
        normal = Make(GUI.skin.label, 17);
        small = Make(GUI.skin.label, 14);
        small.wordWrap = true;
        smallCenter = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
        center = Make(GUI.skin.label, 20, FontStyle.Bold, TextAnchor.MiddleCenter);
        button = Make(GUI.skin.button, 16, FontStyle.Bold, TextAnchor.MiddleCenter);
        accent = new GUIStyle(button);
        accent.normal.background = accentTex;
        accent.hover.background = accentTex;
        accent.normal.textColor = accent.hover.textColor = Color.white;
        tabOn = new GUIStyle(accent);
        tabOff = new GUIStyle(button);
        field = Make(GUI.skin.textField, 17);
        field.normal.textColor = field.focused.textColor = Color.white;
        box = new GUIStyle(GUI.skin.box) { padding = new RectOffset(14, 14, 10, 10) };
        box.normal.background = panelTex;
        LabelStyle = Make(GUI.skin.label, 15, FontStyle.Bold, TextAnchor.LowerCenter);
        BubbleStyle = Make(GUI.skin.box, 15, FontStyle.Bold, TextAnchor.MiddleCenter);
        BubbleStyle.normal.background = Tex(new Color(1f, 1f, 1f, 0.92f));
        BubbleStyle.normal.textColor = new Color(0.1f, 0.12f, 0.16f);
    }

    private float S(float v) => v * UiScale;

    private void OnGUI()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return;
        BuildStyles();

        if (!nm.IsListening) DrawMainMenu();
        else DrawSessionPanel(nm);

        var gm = GameManager.Instance;
        if (nm.IsListening && gm != null && gm.IsSpawned) DrawHud(nm, gm);

        if (nm.IsListening && gm != null && gm.IsSpawned && (Application.isMobilePlatform || CloudPlatform.Query("touch") != null))
            DrawTouchPad(nm);

        TypingText = GUIUtility.keyboardControl != 0;
    }

    private void DrawMainMenu()
    {
        bool busy = Online != null && Online.Busy;
        float w = S(470), h = S(Tab == 0 ? 600 : 470);
        GUILayout.BeginArea(new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h), box);
        GUILayout.Label("REBUT KRISTAL CLOUD", title);
        GUILayout.Label(CloudPlatform.IsWeb ? "Cloud gaming · main langsung di browser tanpa instal"
                                            : "Duel 1 lawan 1 · lintas platform (PC & browser)", smallCenter);
        GUILayout.Space(S(8));
        GUILayout.Label("Nama pemain", small);
        PlayerNameInput = GUILayout.TextField(PlayerNameInput, 16, field, GUILayout.Height(S(30)));
        GUILayout.Space(S(8));
        if (CloudPlatform.IsWeb) Tab = 0;       // browser tidak bisa membuka port UDP (LAN)
        else
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("ONLINE (Cloud)", Tab == 0 ? tabOn : tabOff, GUILayout.Height(S(32)))) Tab = 0;
            if (GUILayout.Button("LAN", Tab == 1 ? tabOn : tabOff, GUILayout.Height(S(32)))) Tab = 1;
            GUILayout.EndHorizontal();
        }
        GUILayout.Space(S(8));

        if (Tab == 0)
        {
            GUI.enabled = Online != null && Online.Ready && !busy;
            if (GUILayout.Button("Quick Match (cari lawan otomatis)", accent, GUILayout.Height(S(38)))) OnlineAction("quick");
            if (GUILayout.Button("Buat Room Baru", button, GUILayout.Height(S(34)))) OnlineAction("create");
            GUILayout.Space(S(4));
            GUILayout.BeginHorizontal();
            GUILayout.Label("Kode room:", small, GUILayout.Width(S(90)));
            CodeInput = GUILayout.TextField(CodeInput, 10, field, GUILayout.Height(S(30))).ToUpperInvariant();
            if (GUILayout.Button("Gabung", button, GUILayout.Width(S(90)), GUILayout.Height(S(30)))) OnlineAction("join");
            GUILayout.EndHorizontal();
            GUILayout.Space(S(4));
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b>Daftar room publik</b>", small);
            if (GUILayout.Button("Muat ulang", button, GUILayout.Width(S(110)), GUILayout.Height(S(26)))) Online.RefreshRooms();
            GUILayout.EndHorizontal();
            if (Online != null)
            {
                if (!Online.RoomListLoaded) GUILayout.Label("Tekan Muat ulang untuk melihat room.", small);
                else if (Online.RoomList.Count == 0) GUILayout.Label("Belum ada room publik.", small);
                foreach (var r in Online.RoomList.Take(4))
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"{r.Name}  ({r.MaxPlayers - r.AvailableSlots}/{r.MaxPlayers})", small);
                    GUI.enabled = Online.Ready && !busy && r.AvailableSlots > 0;
                    if (GUILayout.Button(r.AvailableSlots > 0 ? "Masuk" : "Penuh", button, GUILayout.Width(S(80)), GUILayout.Height(S(24))))
                        OnlineAction("joinId", r.Id, r.Name);
                    GUI.enabled = Online.Ready && !busy;
                    GUILayout.EndHorizontal();
                }
            }
            GUI.enabled = true;
            GUILayout.FlexibleSpace();
            GUILayout.Label(Online != null ? $"<color=#9fd8ff>{Online.Status}</color>" : "", smallCenter);
        }
        else
        {
            GUILayout.Label("IP host (untuk client)", small);
            IpInput = GUILayout.TextField(IpInput, 40, field, GUILayout.Height(S(30)));
            GUILayout.Label("Port", small);
            PortInput = GUILayout.TextField(PortInput, 5, field, GUILayout.Height(S(30)));
            GUILayout.Space(S(8));
            if (GUILayout.Button("Buat Room LAN (Host)", accent, GUILayout.Height(S(36)))) ConnectLan("host");
            if (GUILayout.Button("Gabung LAN (Client)", button, GUILayout.Height(S(36)))) ConnectLan("client");
            GUILayout.FlexibleSpace();
        }
        GUILayout.Label(message, smallCenter);
        GUILayout.EndArea();
        DrawLeaderboardPanel(new Rect((Screen.width + w) / 2f + S(14), (Screen.height - h) / 2f, S(280), S(260)));
    }

    // Papan peringkat global (data dari cloud).
    private void DrawLeaderboardPanel(Rect r)
    {
        var lb = CloudLeaderboard.Instance;
        if (lb == null) return;
        if (r.xMax > Screen.width - S(4)) return;            // layar terlalu sempit
        GUILayout.BeginArea(r, box);
        GUILayout.Label("<b>Papan Peringkat Global</b>", normal);
        GUILayout.Label("<color=#8fa3bb>tersimpan di cloud (UGS Leaderboards)</color>", small);
        GUILayout.Space(S(4));
        if (!lb.Loaded) GUILayout.Label(lb.Status.Length > 0 ? lb.Status : "Memuat...", small);
        else if (lb.Top.Count == 0) GUILayout.Label("Belum ada skor. Jadilah yang pertama!", small);
        foreach (var line in lb.Lines()) GUILayout.Label(line, small);
        GUILayout.FlexibleSpace();
        string mine = lb.MySummary();
        if (mine.Length > 0) GUILayout.Label($"<color=#ffd54a>{mine}</color>", small);
        GUILayout.EndArea();
    }

    private void DrawSessionPanel(NetworkManager nm)
    {
        var gm = GameManager.Instance;
        string mode = nm.IsHost ? "Host" : nm.IsServer ? "Server" : "Client";
        string net = LanSession ? "LAN (UDP langsung)" : "Internet (Unity Relay)";
        GUILayout.BeginArea(new Rect(S(10), S(10), S(300), Screen.height - S(20)));
        GUILayout.BeginVertical(box);
        GUILayout.Label($"<b>{mode}</b> · {net}", small);

        if (!LanSession && Online != null && !string.IsNullOrEmpty(Online.JoinCode))
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Kode room: <b><color=#ffd54a><size={Mathf.RoundToInt(22 * UiScale)}>{Online.JoinCode}</size></color></b>", normal);
            if (GUILayout.Button("Salin", button, GUILayout.Width(S(60)), GUILayout.Height(S(26))))
                CloudPlatform.Copy(Online.JoinCode);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Salin Link Undangan", button, GUILayout.Height(S(26))))
            {
                CloudPlatform.Copy(CloudPlatform.InviteLink(Online.JoinCode));
                message = "Link undangan disalin";
            }
            GUILayout.Label($"<color=#8fa3bb>{CloudPlatform.InviteLink(Online.JoinCode)}</color>", small);
        }
        if (!LanSession && Online != null && Online.InSession)
            GUILayout.Label($"Relay: {(nm.IsHost ? Online.ActiveRegion : "region host")} · Lobby: {Online.Session.PlayerCount}/{Online.Session.MaxPlayers}", small);
        if (LanSession && nm.IsServer)
            GUILayout.Label($"IP LAN: {(lanIps.Length > 0 ? string.Join(", ", lanIps) : "-")}  Port {PortInput}", small);
        if (!nm.IsServer && !nm.IsConnectedClient)
            GUILayout.Label("Menghubungkan...", small);

        GUILayout.Label($"Perangkat: {CloudPlatform.BrowserName()}", small);
        string rtt = nm.IsServer ? "-" : Rtt(nm) + " ms";
        GUILayout.Label($"Pemain: {PlayerController.All.Count}/{GameManager.MaxPlayers}    RTT: {rtt}", small);

        if (gm != null && gm.IsSpawned && (gm.State.Value == GameState.Lobby || gm.State.Value == GameState.Finished))
        {
            GUILayout.Space(S(4));
            foreach (var p in PlayerController.All.OrderBy(p => p.OwnerClientId))
            {
                string hex = ColorUtility.ToHtmlStringRGB(p.PlayerColor);
                string st = p.Ready.Value ? "<color=#7CFC9A>SIAP</color>" : "<color=#aaaaaa>belum siap</color>";
                GUILayout.Label($"<color=#{hex}>{p.DisplayName}</color>{(p.IsOwner ? " (Anda)" : "")}: {st}", small);
            }
            var me = LocalPlayer(nm);
            if (PlayerController.All.Count < GameManager.MaxPlayers)
                GUILayout.Label("<color=#ffd54a>Menunggu lawan bergabung...</color>", small);
            if (me != null)
            {
                string label = me.Ready.Value ? "Batal Siap (R)" : "Siap! (R)";
                if (GUILayout.Button(label, me.Ready.Value ? button : accent, GUILayout.Height(S(36)))) me.RequestReady(!me.Ready.Value);
                GUILayout.Label("Ronde mulai otomatis saat kedua pemain siap.", small);
            }
        }

        var local = LocalPlayer(nm);
        if (local != null)
        {
            GUILayout.Space(S(4));
            GUILayout.Label("Quick chat (tombol 1-4):", small);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < 2; i++)
                if (GUILayout.Button($"{i + 1}. {PlayerController.QuickChats[i]}", button, GUILayout.Height(S(26)))) local.RequestChat(i);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            for (int i = 2; i < 4; i++)
                if (GUILayout.Button($"{i + 1}. {PlayerController.QuickChats[i]}", button, GUILayout.Height(S(26)))) local.RequestChat(i);
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(S(4));
        if (CloudPlatform.IsWeb && GUILayout.Button(Screen.fullScreen ? "Keluar Layar Penuh" : "Layar Penuh", button, GUILayout.Height(S(28))))
            Screen.fullScreen = !Screen.fullScreen;
        if (GUILayout.Button(nm.IsServer ? "Tutup Room" : "Keluar", button, GUILayout.Height(S(30)))) Leave();
        if (message.Length > 0) GUILayout.Label($"<color=#9fd8ff>{message}</color>", small);
        GUILayout.Space(S(4));
        GUILayout.Label("Gerak: WASD/panah · Dash: Spasi", small);
        GUILayout.Label("<color=#7fd3ff>Kristal +1</color>  <color=#ffd54a>Emas +3</color>  <color=#ff6b6b>Bom -2</color>\n" +
                        "<color=#fff176>Petir: cepat 5 dtk</color>  <color=#7dffbf>Perisai: tahan bom</color>", small);
        GUILayout.EndVertical();
        GUILayout.EndArea();
    }

    // Tombol sentuh untuk pemain yang membuka game dari HP.
    private void DrawTouchPad(NetworkManager nm)
    {
        var me = LocalPlayer(nm);
        if (me == null) return;
        float b = S(70), x0 = S(20), y0 = Screen.height - S(20) - b * 3;
        Vector2 v = Vector2.zero;
        if (GUI.RepeatButton(new Rect(x0 + b, y0, b, b), "^", button)) v.y += 1;
        if (GUI.RepeatButton(new Rect(x0 + b, y0 + b * 2, b, b), "v", button)) v.y -= 1;
        if (GUI.RepeatButton(new Rect(x0, y0 + b, b, b), "<", button)) v.x -= 1;
        if (GUI.RepeatButton(new Rect(x0 + b * 2, y0 + b, b, b), ">", button)) v.x += 1;
        if (GUI.Button(new Rect(Screen.width - S(20) - b * 1.4f, Screen.height - S(20) - b * 1.4f, b * 1.4f, b * 1.4f), "DASH", accent))
            me.RequestDash();
        if (Event.current.type == EventType.Repaint) me.InputOverride = v;
    }

    private static PlayerController LocalPlayer(NetworkManager nm)
    {
        if (!nm.IsClient) return null;
        var obj = nm.SpawnManager?.GetLocalPlayerObject();
        return obj != null ? obj.GetComponent<PlayerController>() : null;
    }

    private static string Rtt(NetworkManager nm)
    {
        try { return nm.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId).ToString(); }
        catch { return "-"; }
    }

    private void DrawHud(NetworkManager nm, GameManager gm)
    {
        var players = PlayerController.All.OrderBy(p => p.OwnerClientId).ToList();
        float t = gm.TimeLeft;

        // ----- Bar VS di tengah atas -----
        float bw = S(620), bh = S(92);
        var bar = new Rect((Screen.width - bw) / 2f, S(10), bw, bh);
        GUI.Box(bar, GUIContent.none, box);
        string timeText, stateText;
        switch (gm.State.Value)
        {
            case GameState.Countdown:
                timeText = Mathf.Max(1, Mathf.CeilToInt(t)).ToString(); stateText = $"Ronde {gm.Round.Value} · bersiap"; break;
            case GameState.Playing:
                int sec = Mathf.CeilToInt(t);
                timeText = (sec <= 10 ? "<color=#ff6b6b>" : "") + $"{sec / 60}:{sec % 60:00}" + (sec <= 10 ? "</color>" : "");
                stateText = $"Ronde {gm.Round.Value}"; break;
            case GameState.Finished:
                timeText = "0:00"; stateText = $"Ronde {gm.Round.Value} selesai"; break;
            default:
                timeText = "1:00"; stateText = "Lobi"; break;
        }
        GUI.Label(new Rect(bar.x, bar.y + S(4), bw, S(50)), timeText, big);
        GUI.Label(new Rect(bar.x, bar.y + S(54), bw, S(28)), stateText, smallCenter);
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? bar.x + S(14) : bar.x + bw - S(214);
            var align = i == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            if (i < players.Count)
            {
                var p = players[i];
                string hex = ColorUtility.ToHtmlStringRGB(p.PlayerColor);
                var nameSt = new GUIStyle(normal) { alignment = align };
                var scoreSt = new GUIStyle(big) { alignment = align, fontSize = Mathf.RoundToInt(34 * UiScale) };
                GUI.Label(new Rect(x, bar.y + S(6), S(200), S(26)), $"<color=#{hex}><b>{p.DisplayName}</b></color>{(p.IsOwner ? " (Anda)" : "")}", nameSt);
                GUI.Label(new Rect(x, bar.y + S(30), S(200), S(40)), p.Score.Value.ToString(), scoreSt);
                GUI.Label(new Rect(x, bar.y + S(66), S(200), S(22)), $"Menang: {p.Wins.Value}", new GUIStyle(small) { alignment = align });
            }
            else
            {
                GUI.Label(new Rect(x, bar.y + S(30), S(200), S(30)), "<color=#888888>menunggu lawan...</color>", new GUIStyle(small) { alignment = align });
            }
        }

        // ----- Status pemain lokal (kanan bawah) -----
        var me = LocalPlayer(nm);
        if (me != null && gm.State.Value == GameState.Playing)
        {
            float pw = S(240), ph = S(108);
            GUILayout.BeginArea(new Rect(Screen.width - pw - S(10), Screen.height - ph - S(10), pw, ph), box);
            float cd = me.DashCooldownLeft;
            GUILayout.Label(cd <= 0f ? "Dash (Spasi): <color=#7CFC9A>SIAP</color>" : $"Dash: {cd:0.0} dtk", small);
            var r = GUILayoutUtility.GetRect(pw - S(28), S(8));
            GUI.DrawTexture(r, barBg);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width * (1f - cd / PlayerController.DashCooldown), r.height), barFg);
            double now = gm.Now;
            GUILayout.Label(me.Boosted ? $"<color=#fff176>Petir: {(me.BoostUntil.Value - now):0.0} dtk</color>" : "<color=#777777>Petir: -</color>", small);
            GUILayout.Label(me.Shielded ? $"<color=#7dffbf>Perisai: {(me.ShieldUntil.Value - now):0.0} dtk</color>" : "<color=#777777>Perisai: -</color>", small);
            GUILayout.EndArea();
        }

        // ----- Riwayat kejadian (kiri bawah) -----
        float fy = Screen.height - S(10) - S(22) * gm.Feed.Count;
        foreach (var (text, color, time) in gm.Feed)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.Label(new Rect(S(15), fy + 1, S(640), S(22)), text, small);
            GUI.color = new Color(color.r, color.g, color.b, Mathf.Clamp01(1.5f - (Time.time - time) / 8f) + 0.3f);
            GUI.Label(new Rect(S(14), fy, S(640), S(22)), text, small);
            GUI.color = old;
            fy += S(22);
        }

        // ----- Hitung mundur besar dan panel hasil -----
        if (gm.State.Value == GameState.Countdown)
        {
            var huge = new GUIStyle(big) { fontSize = Mathf.RoundToInt(120 * UiScale) };
            GUI.Label(new Rect(0, Screen.height / 2f - S(80), Screen.width, S(160)), Mathf.Max(1, Mathf.CeilToInt(t)).ToString(), huge);
        }
        else if (gm.State.Value == GameState.Finished)
        {
            var ranking = players.OrderByDescending(p => p.Score.Value).ToList();
            float w = S(560), h = S(175) + S(30) * ranking.Count;
            GUILayout.BeginArea(new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h), box);
            GUILayout.Label("WAKTU HABIS!", title);
            GUILayout.Label(gm.ResultText.Value.ToString(), center);
            GUILayout.Space(S(6));
            for (int i = 0; i < ranking.Count; i++)
            {
                var p = ranking[i];
                string hex = ColorUtility.ToHtmlStringRGB(p.PlayerColor);
                GUILayout.Label($"{i + 1}.  <color=#{hex}>{p.DisplayName}</color>{(p.IsOwner ? " (Anda)" : "")}  -  {p.Score.Value} poin  ·  total menang {p.Wins.Value}",
                                new GUIStyle(normal) { alignment = TextAnchor.MiddleCenter });
            }
            var lb = CloudLeaderboard.Instance;
            if (lb != null && lb.MySummary().Length > 0)
                GUILayout.Label($"<color=#ffd54a>{lb.MySummary()}</color>", smallCenter);
            GUILayout.Label("Tekan Siap (R) untuk main lagi", smallCenter);
            GUILayout.EndArea();
        }
    }
}
