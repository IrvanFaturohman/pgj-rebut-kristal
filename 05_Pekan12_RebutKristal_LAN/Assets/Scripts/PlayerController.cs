using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

// Pemain dikendalikan secara server-authoritative:
// client (pemilik) hanya mengirim arah input, server yang menggerakkan
// dan menyimpan skor. Posisi direplikasi oleh NetworkTransform.
[RequireComponent(typeof(NetworkTransform))]
public class PlayerController : NetworkBehaviour
{
    public const float Speed = 6f;

    public static readonly Color[] Palette =
    {
        new Color(0.20f, 0.60f, 1.00f), // biru
        new Color(1.00f, 0.35f, 0.30f), // merah
        new Color(0.30f, 0.85f, 0.40f), // hijau
        new Color(1.00f, 0.80f, 0.20f), // kuning
        new Color(0.75f, 0.40f, 1.00f), // ungu
        new Color(1.00f, 0.55f, 0.15f), // oranye
        new Color(0.20f, 0.90f, 0.90f), // toska
        new Color(1.00f, 0.45f, 0.75f), // merah muda
    };

    public NetworkVariable<int> Score = new(
        0, NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    public NetworkVariable<FixedString32Bytes> PlayerName = new(
        default, NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    // Hanya dipakai server: arah terakhir yang dikirim pemilik.
    private Vector2 serverInput;
    private Vector2 lastSentInput;
    private float lastSentTime;

    // Diisi oleh AutoDemo saat pengujian otomatis (null = pakai keyboard).
    public Vector2? InputOverride;

    // Daftar semua pemain yang sedang aktif (di server maupun client).
    public static readonly System.Collections.Generic.List<PlayerController> All = new();

    public Color PlayerColor => Palette[(int)(OwnerClientId % (ulong)Palette.Length)];
    public string DisplayName =>
        PlayerName.Value.Length > 0 ? PlayerName.Value.ToString() : $"Pemain {OwnerClientId}";

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        var rend = GetComponentInChildren<Renderer>();
        if (rend != null) rend.material.color = PlayerColor;

        // Posisi awal sudah ditetapkan server saat connection approval
        // (GameManager.ApprovalCheck), jadi di sini cukup mengirim nama.
        if (IsOwner)
            SetNameRpc(NetworkMenu.LocalPlayerName);
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
    }

    [Rpc(SendTo.Server)]
    private void SetNameRpc(FixedString32Bytes name, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        string n = name.ToString().Trim();
        if (n.Length == 0) n = $"Pemain {OwnerClientId}";
        if (n.Length > 16) n = n.Substring(0, 16);
        PlayerName.Value = new FixedString32Bytes(n);
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (IsOwner) ReadAndSendInput();
        if (IsServer) ServerMove();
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
        }
        if (input.sqrMagnitude > 1f) input.Normalize();

        // Kirim hanya saat arah berubah (plus pengiriman ulang tiap 0,5 s),
        // sehingga lalu lintas jaringan kecil.
        if ((input - lastSentInput).sqrMagnitude > 0.0001f || Time.time - lastSentTime > 0.5f)
        {
            lastSentInput = input;
            lastSentTime = Time.time;
            MoveInputRpc(input);
        }
    }

    [Rpc(SendTo.Server)]
    private void MoveInputRpc(Vector2 input, RpcParams rpcParams = default)
    {
        // Validasi di server: hanya pemilik objek, panjang vektor maksimal 1.
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        if (float.IsNaN(input.x) || float.IsNaN(input.y)) return;
        serverInput = Vector2.ClampMagnitude(input, 1f);
    }

    private void ServerMove()
    {
        var gm = GameManager.Instance;
        if (gm == null || gm.State.Value != GameState.Playing) return;
        if (serverInput.sqrMagnitude < 0.0001f) return;

        Vector3 delta = new Vector3(serverInput.x, 0f, serverInput.y) * Speed * Time.deltaTime;
        Vector3 next = transform.position + delta;
        float b = GameManager.ArenaHalfSize - 0.5f;
        next.x = Mathf.Clamp(next.x, -b, b);
        next.z = Mathf.Clamp(next.z, -b, b);
        next.y = 1f;
        transform.position = next;
        transform.rotation = Quaternion.LookRotation(new Vector3(serverInput.x, 0f, serverInput.y));
    }

    // Dipanggil server saat ronde baru dimulai.
    public void ServerResetForRound(Vector3 spawn)
    {
        Score.Value = 0;
        serverInput = Vector2.zero;
        GetComponent<NetworkTransform>().Teleport(spawn, Quaternion.identity, transform.localScale);
    }

    public void ServerAddScore(int amount)
    {
        Score.Value = Mathf.Max(0, Score.Value + amount);
    }

    private void OnGUI()
    {
        if (!IsSpawned || Camera.main == null) return;
        Vector3 s = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * 1.4f);
        if (s.z <= 0f) return;
        string label = $"{DisplayName}{(IsOwner ? " (Anda)" : "")}\n{Score.Value}";
        var style = NetworkMenu.LabelStyle;
        var rect = new Rect(s.x - 100f, Screen.height - s.y - 44f, 200f, 44f);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.8f);
        GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), label, style);
        GUI.color = PlayerColor;
        GUI.Label(rect, label, style);
        GUI.color = old;
    }
}
