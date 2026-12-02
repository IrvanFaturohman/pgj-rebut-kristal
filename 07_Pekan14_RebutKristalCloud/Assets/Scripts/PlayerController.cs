using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

// Pemain dikendalikan secara server-authoritative:
// client (pemilik) hanya mengirim input (arah, dash, siap, quick chat),
// server yang menggerakkan, memvalidasi, dan menyimpan seluruh status.
// Posisi direplikasi oleh NetworkTransform, status lain oleh NetworkVariable.
[RequireComponent(typeof(NetworkTransform))]
public class PlayerController : NetworkBehaviour
{
    public const float Speed = 6f;
    public const float BoostMultiplier = 1.6f;
    public const float DashSpeed = 24f;
    public const float DashDuration = 0.16f;
    public const float DashCooldown = 2.5f;
    public const float ChatCooldown = 1.0f;

    public static readonly string[] QuickChats = { "Halo!", "GG!", "Ayo kejar aku!", "Hampir saja!" };

    public static readonly Color[] Palette =
    {
        new Color(0.20f, 0.60f, 1.00f), // biru
        new Color(1.00f, 0.35f, 0.30f), // merah
        new Color(0.30f, 0.85f, 0.40f), // hijau
        new Color(1.00f, 0.80f, 0.20f), // kuning
    };

    public NetworkVariable<int> Score = new(0);
    public NetworkVariable<int> Wins = new(0);
    public NetworkVariable<int> ColorIndex = new(0);
    public NetworkVariable<bool> Ready = new(false);
    public NetworkVariable<FixedString32Bytes> PlayerName = new(default);
    public NetworkVariable<byte> Platform = new(0);     // 0 = PC, 1 = Browser, 2 = HP
    // Waktu server (detik) sampai efek berakhir / dash siap lagi.
    public NetworkVariable<double> BoostUntil = new(0);
    public NetworkVariable<double> ShieldUntil = new(0);
    public NetworkVariable<double> StunUntil = new(0);
    public NetworkVariable<double> DashReadyAt = new(0);

    // ----- hanya dipakai server -----
    private Vector2 serverInput;
    private Vector2 dashDir;
    private float dashLeft;
    private double nextChatAt;

    // ----- hanya dipakai pemilik -----
    private Vector2 lastSentInput;
    private float lastSentTime;
    // Diisi oleh AutoDemo saat pengujian otomatis (null = pakai keyboard).
    public Vector2? InputOverride;

    // ----- tampilan lokal -----
    private string chatText;
    private float chatTime = -10f;
    private Renderer body;
    private GameObject shieldVisual;
    private TrailRenderer trail;

    public static readonly System.Collections.Generic.List<PlayerController> All = new();

    public Color PlayerColor => Palette[ColorIndex.Value % Palette.Length];
    public string DisplayName =>
        PlayerName.Value.Length > 0 ? PlayerName.Value.ToString() : $"Pemain {OwnerClientId}";

    private static double Now => GameManager.Instance != null ? GameManager.Instance.Now : 0;
    public bool Boosted => Now < BoostUntil.Value;
    public bool Shielded => Now < ShieldUntil.Value;
    public bool Stunned => Now < StunUntil.Value;
    public float DashCooldownLeft => Mathf.Max(0f, (float)(DashReadyAt.Value - Now));

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        body = GetComponent<Renderer>();
        shieldVisual = transform.Find("Perisai")?.gameObject;
        trail = GetComponentInChildren<TrailRenderer>();

        if (IsServer)
        {
            // Warna pertama yang belum dipakai pemain lain.
            for (int i = 0; i < Palette.Length; i++)
            {
                bool used = false;
                foreach (var p in All) if (p != this && p.ColorIndex.Value == i) used = true;
                if (!used) { ColorIndex.Value = i; break; }
            }
        }
        ApplyColor();
        ColorIndex.OnValueChanged += (_, _) => ApplyColor();

        // Posisi awal sudah ditetapkan server saat connection approval, cukup kirim nama.
        if (IsOwner) SetNameRpc(NetworkMenu.LocalPlayerName, CloudPlatform.PlatformCode);
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
    }

    private void ApplyColor()
    {
        if (body != null) body.material.color = PlayerColor;
        if (trail != null)
        {
            var c = PlayerColor;
            trail.startColor = new Color(c.r, c.g, c.b, 0.7f);
            trail.endColor = new Color(c.r, c.g, c.b, 0f);
        }
    }

    // ================= RPC dari pemilik ke server =================

    [Rpc(SendTo.Server)]
    private void SetNameRpc(FixedString32Bytes name, byte platform, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        Platform.Value = platform <= 2 ? platform : (byte)0;
        string n = name.ToString().Trim();
        if (n.Length == 0) n = $"Pemain {OwnerClientId}";
        if (n.Length > 16) n = n.Substring(0, 16);
        PlayerName.Value = new FixedString32Bytes(n);
        GameManager.Instance?.ServerAnnounce($"{n} masuk ke room dari {CloudPlatform.PlatformName(Platform.Value)}", ColorIndex.Value + 1);
    }

    [Rpc(SendTo.Server)]
    private void MoveInputRpc(Vector2 input, RpcParams rpcParams = default)
    {
        // Validasi: hanya pemilik objek, bukan NaN, panjang vektor maksimal 1.
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        if (float.IsNaN(input.x) || float.IsNaN(input.y)) return;
        serverInput = Vector2.ClampMagnitude(input, 1f);
    }

    [Rpc(SendTo.Server)]
    private void DashRpc(RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        var gm = GameManager.Instance;
        if (gm == null || gm.State.Value != GameState.Playing) return;
        if (Now < DashReadyAt.Value || Stunned) return;     // masih cooldown / pingsan
        Vector3 f = transform.forward;
        dashDir = serverInput.sqrMagnitude > 0.01f ? serverInput.normalized : new Vector2(f.x, f.z).normalized;
        dashLeft = DashDuration;
        DashReadyAt.Value = Now + DashCooldown;
        gm.ServerEffect(transform.position, FxKind.Dash, 0, OwnerClientId);
    }

    [Rpc(SendTo.Server)]
    private void SetReadyRpc(bool ready, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        var gm = GameManager.Instance;
        if (gm == null || gm.State.Value == GameState.Countdown || gm.State.Value == GameState.Playing) return;
        Ready.Value = ready;
    }

    [Rpc(SendTo.Server)]
    private void ChatRpc(int index, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        if (index < 0 || index >= QuickChats.Length) return;
        double t = Time.timeAsDouble;
        if (t < nextChatAt) return;                         // anti-spam
        nextChatAt = t + ChatCooldown;
        ShowChatRpc(index);
    }

    // Server -> semua client: tampilkan balon chat di atas pemain.
    [Rpc(SendTo.ClientsAndHost)]
    private void ShowChatRpc(int index)
    {
        chatText = QuickChats[index];
        chatTime = Time.time;
        Fx.Instance?.Play(Sfx.Chat);
        GameManager.Instance?.AddFeed($"{DisplayName}: \"{chatText}\"", PlayerColor);
    }

    // Dipanggil dari tombol menu.
    public void RequestReady(bool ready) { if (IsOwner) SetReadyRpc(ready); }
    public void RequestChat(int index) { if (IsOwner) ChatRpc(index); }
    public void RequestDash() { if (IsOwner) DashRpc(); }

    // ================= Loop =================

    private void Update()
    {
        if (!IsSpawned) return;
        if (IsOwner) ReadAndSendInput();
        if (IsServer) ServerMove();
        UpdateVisuals();
    }

    private void ReadAndSendInput()
    {
        Vector2 input = Vector2.zero;
        if (InputOverride.HasValue)
        {
            input = InputOverride.Value;
        }
        else if (Keyboard.current != null && !NetworkMenu.TypingText)
        {
            var k = Keyboard.current;
            if (k.wKey.isPressed || k.upArrowKey.isPressed) input.y += 1f;
            if (k.sKey.isPressed || k.downArrowKey.isPressed) input.y -= 1f;
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) input.x -= 1f;
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) input.x += 1f;
            if (k.spaceKey.wasPressedThisFrame) DashRpc();
            if (k.rKey.wasPressedThisFrame) SetReadyRpc(!Ready.Value);
            if (k.digit1Key.wasPressedThisFrame) ChatRpc(0);
            if (k.digit2Key.wasPressedThisFrame) ChatRpc(1);
            if (k.digit3Key.wasPressedThisFrame) ChatRpc(2);
            if (k.digit4Key.wasPressedThisFrame) ChatRpc(3);
        }
        if (input.sqrMagnitude > 1f) input.Normalize();

        // Kirim hanya saat arah berubah (plus pengiriman ulang tiap 0,5 s)
        // agar lalu lintas jaringan lewat internet tetap kecil.
        if ((input - lastSentInput).sqrMagnitude > 0.0001f || Time.time - lastSentTime > 0.5f)
        {
            lastSentInput = input;
            lastSentTime = Time.time;
            MoveInputRpc(input);
        }
    }

    private void ServerMove()
    {
        var gm = GameManager.Instance;
        if (gm == null || gm.State.Value != GameState.Playing) { dashLeft = 0f; return; }
        if (Stunned) { dashLeft = 0f; return; }

        Vector2 dir = serverInput;
        float speed = Speed * (Boosted ? BoostMultiplier : 1f);
        if (dashLeft > 0f)
        {
            dir = dashDir;
            speed = DashSpeed;
            dashLeft -= Time.deltaTime;
        }
        if (dir.sqrMagnitude < 0.0001f) return;

        Vector3 delta = new Vector3(dir.x, 0f, dir.y) * speed * Time.deltaTime;
        Vector3 next = transform.position + delta;
        float b = GameManager.ArenaHalfSize - 0.5f;
        next.x = Mathf.Clamp(next.x, -b, b);
        next.z = Mathf.Clamp(next.z, -b, b);
        next.y = 1f;
        transform.position = next;
        transform.rotation = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.y));
    }

    // ================= Fungsi server =================

    public void ServerResetForRound(Vector3 spawn)
    {
        Score.Value = 0;
        Ready.Value = false;
        BoostUntil.Value = ShieldUntil.Value = StunUntil.Value = DashReadyAt.Value = 0;
        serverInput = Vector2.zero;
        dashLeft = 0f;
        GetComponent<NetworkTransform>().Teleport(spawn, Quaternion.identity, transform.localScale);
    }

    public void ServerAddScore(int amount) => Score.Value = Mathf.Max(0, Score.Value + amount);

    // ================= Tampilan =================

    private void UpdateVisuals()
    {
        if (shieldVisual != null)
        {
            bool on = Shielded;
            if (shieldVisual.activeSelf != on) shieldVisual.SetActive(on);
            if (on)
            {
                // Berkedip saat sisa perisai < 1,5 detik.
                float left = (float)(ShieldUntil.Value - Now);
                float s = 2.3f + 0.08f * Mathf.Sin(Time.time * 6f);
                shieldVisual.transform.localScale = new Vector3(s, s * 0.55f, s) *
                    (left < 1.5f && Mathf.Repeat(Time.time * 6f, 1f) < 0.4f ? 0.001f : 1f);
            }
        }
        if (trail != null)
        {
            trail.time = Boosted ? 0.45f : 0.18f;
            trail.widthMultiplier = Boosted ? 0.7f : 0.35f;
        }
        if (body != null)
        {
            // Pingsan karena bom: tubuh berkedip abu-abu.
            Color c = PlayerColor;
            if (Stunned && Mathf.Repeat(Time.time * 8f, 1f) < 0.5f) c = Color.Lerp(c, Color.gray, 0.7f);
            body.material.color = c;
        }
    }

    private void OnGUI()
    {
        if (!IsSpawned || Camera.main == null) return;
        Vector3 s = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * 1.4f);
        if (s.z <= 0f) return;
        var style = NetworkMenu.LabelStyle;
        if (style == null) return;
        float k = NetworkMenu.UiScale;

        string status = "";
        if (Stunned) status = " <color=#ff8a80>[PINGSAN]</color>";
        else if (Boosted) status = " <color=#fff176>[CEPAT]</color>";
        string label = $"{DisplayName}{(IsOwner ? " (Anda)" : "")} <size={Mathf.RoundToInt(12 * k)}>[{CloudPlatform.PlatformName(Platform.Value)}]</size>{status}";
        var rect = new Rect(s.x - 150f * k, Screen.height - s.y - 30f * k, 300f * k, 28f * k);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.85f);
        GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), StripColor(label), style);
        GUI.color = PlayerColor;
        GUI.Label(rect, label, style);
        GUI.color = old;

        // Balon quick chat selama 3 detik.
        if (Time.time - chatTime < 3f && !string.IsNullOrEmpty(chatText))
        {
            var bs = NetworkMenu.BubbleStyle;
            var size = bs.CalcSize(new GUIContent(chatText));
            var br = new Rect(s.x - size.x / 2f - 8f * k, rect.y - size.y - 14f * k, size.x + 16f * k, size.y + 8f * k);
            GUI.Box(br, chatText, bs);
        }
    }

    private static string StripColor(string s) =>
        System.Text.RegularExpressions.Regex.Replace(s, "<.*?>", "");
}
