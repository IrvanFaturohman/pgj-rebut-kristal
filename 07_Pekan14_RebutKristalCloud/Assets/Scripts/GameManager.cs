using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

public enum GameState { Lobby = 0, Countdown = 1, Playing = 2, Finished = 3 }
public enum FxKind { Pickup = 0, Bomb = 1, ShieldBlock = 2, PowerUp = 3, Dash = 4 }

// Pengatur ronde (objek jaringan yang diletakkan di scene).
// Semua aturan dijalankan di server: batas 2 pemain, sistem siap, waktu 60 detik,
// kemunculan objek, pengambilan objek, power-up, skor, dan penentuan pemenang.
public class GameManager : NetworkBehaviour
{
    public const int MaxPlayers = 2;
    public const float ArenaHalfSize = 9f;
    public const float RoundSeconds = 60f;
    public const float CountdownSeconds = 3f;
    public const float PickupRadius = 1.0f;
    public const float BombLifetime = 8f;      // bom hilang sendiri setelah 8 detik
    public const float PowerUpLifetime = 10f;  // power-up hilang setelah 10 detik
    public const float BoostSeconds = 5f;
    public const float ShieldSeconds = 6f;
    public const float StunSeconds = 1.0f;

    public static GameManager Instance { get; private set; }

    public GameObject KristalPrefab;
    public GameObject KristalEmasPrefab;
    public GameObject BomPrefab;
    public GameObject PetirPrefab;
    public GameObject PerisaiPrefab;

    public NetworkVariable<GameState> State = new(GameState.Lobby);
    public NetworkVariable<double> StartTime = new(0);   // waktu server saat ronde mulai
    public NetworkVariable<double> EndTime = new(0);     // waktu server saat ronde berakhir
    public NetworkVariable<int> Round = new(0);
    public NetworkVariable<FixedString128Bytes> ResultText = new(default);

    private readonly List<Collectible> active = new();
    private readonly Dictionary<Collectible, float> spawnedAt = new();
    private float nextSpawnTime, nextPowerUpTime;
    private int lastBeep = -1;

    // Riwayat kejadian untuk HUD (diisi lewat RPC di semua client).
    public readonly List<(string text, Color color, float time)> Feed = new();

    private void Awake() { Instance = this; }

    public override void OnNetworkSpawn()
    {
        State.OnValueChanged += OnStateChanged;
    }

    public override void OnNetworkDespawn()
    {
        State.OnValueChanged -= OnStateChanged;
        active.Clear();
        spawnedAt.Clear();
        Feed.Clear();
    }

    public double Now => NetworkManager != null ? NetworkManager.ServerTime.Time : 0;

    public float TimeLeft
    {
        get
        {
            switch (State.Value)
            {
                case GameState.Countdown: return (float)(StartTime.Value - Now);
                case GameState.Playing: return Mathf.Max(0f, (float)(EndTime.Value - Now));
                case GameState.Finished: return 0f;
                default: return RoundSeconds;
            }
        }
    }

    // ===== Connection approval: maksimal 2 pemain =====

    public static void ApprovalCheck(NetworkManager.ConnectionApprovalRequest req,
                                     NetworkManager.ConnectionApprovalResponse res)
    {
        var nm = NetworkManager.Singleton;
        bool isHostSelf = req.ClientNetworkId == NetworkManager.ServerClientId;
        int players = nm.ConnectedClientsIds.Count(id => id != req.ClientNetworkId);
        bool running = Instance != null && Instance.IsSpawned &&
                       (Instance.State.Value == GameState.Countdown || Instance.State.Value == GameState.Playing);

        res.CreatePlayerObject = true;
        res.Position = SpawnPointFor(players);
        res.Rotation = Quaternion.identity;
        res.Pending = false;

        if (!isHostSelf && players >= MaxPlayers)
        {
            res.Approved = false;
            res.Reason = $"Room penuh (maksimal {MaxPlayers} pemain)";
        }
        else if (!isHostSelf && running)
        {
            res.Approved = false;
            res.Reason = "Pertandingan sedang berjalan, coba lagi nanti";
        }
        else
        {
            res.Approved = true;
        }
        Debug.Log($"[Server] Permintaan koneksi client {req.ClientNetworkId}: " +
                  (res.Approved ? "diterima" : "DITOLAK - " + res.Reason) + $" (pemain saat ini {players})");
    }

    // Pemain 1 di kiri, pemain 2 di kanan arena.
    public static Vector3 SpawnPointFor(int slot) =>
        new Vector3(slot % 2 == 0 ? -4f : 4f, 1f, 0f);

    // ===== Alur ronde (server) =====

    public void ServerStartRound()
    {
        if (!IsServer) return;
        if (State.Value == GameState.Countdown || State.Value == GameState.Playing) return;
        if (PlayerController.All.Count < MaxPlayers) return;

        ClearCollectibles();
        var ordered = PlayerController.All.OrderBy(p => p.OwnerClientId).ToList();
        for (int i = 0; i < ordered.Count; i++)
            ordered[i].ServerResetForRound(SpawnPointFor(i));

        Round.Value++;
        ResultText.Value = default;
        StartTime.Value = Now + CountdownSeconds;
        EndTime.Value = StartTime.Value + RoundSeconds;
        State.Value = GameState.Countdown;
        ServerAnnounce($"Ronde {Round.Value} dimulai!", 0);
        Debug.Log($"[Server] Ronde {Round.Value} dimulai: " +
                  string.Join(" vs ", ordered.Select(p => p.DisplayName)));
    }

    private void Update()
    {
        if (!IsSpawned) return;
        ClientCountdownBeep();
        if (!IsServer) return;

        int count = PlayerController.All.Count;

        // Lobi / selesai: ronde otomatis dimulai bila 2 pemain sama-sama siap.
        if (State.Value == GameState.Lobby || State.Value == GameState.Finished)
        {
            if (count == MaxPlayers && PlayerController.All.All(p => p.Ready.Value))
                ServerStartRound();
            return;
        }

        // Lawan keluar di tengah ronde: ronde dibatalkan.
        if (count < MaxPlayers)
        {
            ClearCollectibles();
            State.Value = GameState.Lobby;
            ServerAnnounce("Lawan keluar, ronde dibatalkan", 0);
            Debug.Log("[Server] Pemain kurang dari 2, ronde dibatalkan");
            return;
        }

        if (State.Value == GameState.Countdown && Now >= StartTime.Value)
        {
            State.Value = GameState.Playing;
            for (int i = 0; i < TargetCount(); i++) SpawnCollectible(false);
            nextPowerUpTime = Time.time + 6f;
        }

        if (State.Value != GameState.Playing) return;

        CheckPickups();

        if (active.Count(c => c != null && !c.IsPowerUp) < TargetCount() && Time.time >= nextSpawnTime)
        {
            SpawnCollectible(false);
            nextSpawnTime = Time.time + 0.5f;
        }
        // Power-up muncul berkala (maksimal satu di arena).
        if (Time.time >= nextPowerUpTime && !active.Any(c => c != null && c.IsPowerUp))
        {
            SpawnCollectible(true);
            nextPowerUpTime = Time.time + Random.Range(7f, 11f);
        }

        if (Now >= EndTime.Value) EndRound();
    }

    private const int TargetCountValue = 8;
    private static int TargetCount() => TargetCountValue;

    private void SpawnCollectible(bool powerUp)
    {
        GameObject prefab;
        if (powerUp) prefab = Random.value < 0.5f ? PetirPrefab : PerisaiPrefab;
        else
        {
            float r = Random.value;
            prefab = r < 0.68f ? KristalPrefab : r < 0.84f ? KristalEmasPrefab : BomPrefab;
        }

        Vector3 pos = Vector3.zero;
        float b = ArenaHalfSize - 1f;
        for (int attempt = 0; attempt < 25; attempt++)
        {
            pos = new Vector3(Random.Range(-b, b), 0.8f, Random.Range(-b, b));
            bool tooClose = PlayerController.All.Any(p => FlatDist(p.transform.position, pos) < 2.5f) ||
                            active.Any(c => c != null && FlatDist(c.transform.position, pos) < 1.5f);
            if (!tooClose) break;
        }

        var go = Instantiate(prefab, pos, Quaternion.identity);
        go.GetComponent<NetworkObject>().Spawn(true);
        var col = go.GetComponent<Collectible>();
        active.Add(col);
        spawnedAt[col] = Time.time;
    }

    private void CheckPickups()
    {
        double now = Now;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            var c = active[i];
            if (c == null || !c.IsSpawned) { active.RemoveAt(i); continue; }

            float age = Time.time - spawnedAt[c];
            if ((c.Kind == CollectibleKind.Bom && age > BombLifetime) || (c.IsPowerUp && age > PowerUpLifetime))
            {
                Remove(i);
                continue;
            }

            PlayerController taker = null;
            float best = PickupRadius;
            foreach (var p in PlayerController.All)
            {
                float d = FlatDist(p.transform.position, c.transform.position);
                if (d < best) { best = d; taker = p; }
            }
            if (taker == null) continue;

            Vector3 pos = c.transform.position;
            int color = taker.ColorIndex.Value + 1;
            switch (c.Kind)
            {
                case CollectibleKind.Bom when taker.Shielded:
                    taker.ShieldUntil.Value = 0;               // perisai habis menahan bom
                    ServerEffect(pos, FxKind.ShieldBlock, 0, taker.OwnerClientId);
                    ServerAnnounce($"Perisai {taker.DisplayName} menahan bom!", color);
                    break;
                case CollectibleKind.Bom:
                    taker.ServerAddScore(c.Points);
                    taker.StunUntil.Value = now + StunSeconds;
                    ServerEffect(pos, FxKind.Bomb, c.Points, taker.OwnerClientId);
                    ServerAnnounce($"{taker.DisplayName} kena bom! -2 dan pingsan 1 detik", color);
                    break;
                case CollectibleKind.Petir:
                    taker.BoostUntil.Value = now + BoostSeconds;
                    ServerEffect(pos, FxKind.PowerUp, (int)CollectibleKind.Petir, taker.OwnerClientId);
                    ServerAnnounce($"{taker.DisplayName} mendapat PETIR (cepat {BoostSeconds:0} detik)", color);
                    break;
                case CollectibleKind.Perisai:
                    taker.ShieldUntil.Value = now + ShieldSeconds;
                    ServerEffect(pos, FxKind.PowerUp, (int)CollectibleKind.Perisai, taker.OwnerClientId);
                    ServerAnnounce($"{taker.DisplayName} mendapat PERISAI ({ShieldSeconds:0} detik)", color);
                    break;
                default:
                    taker.ServerAddScore(c.Points);
                    ServerEffect(pos, FxKind.Pickup, c.Points, taker.OwnerClientId);
                    break;
            }
            Debug.Log($"[Server] {taker.DisplayName} (client {taker.OwnerClientId}) mengambil {c.Kind} -> skor {taker.Score.Value}");
            Remove(i);
        }
    }

    private void Remove(int index)
    {
        var c = active[index];
        active.RemoveAt(index);
        spawnedAt.Remove(c);
        if (c.IsSpawned) c.NetworkObject.Despawn(true);
    }

    private void EndRound()
    {
        State.Value = GameState.Finished;
        ClearCollectibles();

        var ranking = PlayerController.All.OrderByDescending(p => p.Score.Value).ToList();
        string text;
        if (ranking.Count == 0) text = "Tidak ada pemain";
        else
        {
            int top = ranking[0].Score.Value;
            var winners = ranking.Where(p => p.Score.Value == top).ToList();
            if (winners.Count > 1) text = $"Seri! Sama-sama {top} poin";
            else
            {
                winners[0].Wins.Value++;
                text = $"Pemenang: {winners[0].DisplayName} ({top} poin)";
            }
        }
        foreach (var p in PlayerController.All) p.Ready.Value = false;
        ResultText.Value = Fs(text);
        ServerAnnounce($"Waktu habis! {text}", 0);
        Debug.Log($"[Server] Ronde {Round.Value} selesai. {text}. Skor: " +
                  string.Join(", ", ranking.Select(p => $"{p.DisplayName}={p.Score.Value} (menang {p.Wins.Value})")));
    }

    private void ClearCollectibles()
    {
        foreach (var c in active)
            if (c != null && c.IsSpawned) c.NetworkObject.Despawn(true);
        active.Clear();
        spawnedAt.Clear();
    }

    // ===== Pesan & efek ke semua client =====

    public void ServerAnnounce(string text, int colorIndex)
    {
        if (IsServer) AnnounceRpc(Fs(text), colorIndex);
    }

    public void ServerEffect(Vector3 pos, FxKind kind, int value, ulong clientId)
    {
        if (IsServer) EffectRpc(pos, kind, value, clientId);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void AnnounceRpc(FixedString128Bytes text, int colorIndex)
    {
        Color col = colorIndex == 0 ? Color.white
            : PlayerController.Palette[(colorIndex - 1) % PlayerController.Palette.Length];
        AddFeed(text.ToString(), col);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void EffectRpc(Vector3 pos, FxKind kind, int value, ulong clientId)
    {
        Fx.Instance?.PlayEffect(pos, kind, value, clientId == NetworkManager.LocalClientId);
    }

    public void AddFeed(string text, Color color)
    {
        Feed.Add((text, color, Time.time));
        if (Feed.Count > 6) Feed.RemoveAt(0);
    }

    // Suara saat status ronde berubah (dijalankan di setiap client).
    private void OnStateChanged(GameState prev, GameState next)
    {
        if (Fx.Instance == null) return;
        if (next == GameState.Playing) Fx.Instance.Play(Sfx.Start);
        else if (next == GameState.Finished)
        {
            Fx.Instance.Play(Sfx.Win);
            StartCoroutine(SubmitScoreLater());
        }
    }

    // Setiap pemain mengirim skor akhirnya sendiri ke papan peringkat cloud.
    private System.Collections.IEnumerator SubmitScoreLater()
    {
        yield return new WaitForSeconds(0.5f);   // tunggu nilai skor akhir tersinkron
        var nm = NetworkManager;
        if (nm == null || !nm.IsClient) yield break;
        var obj = nm.SpawnManager.GetLocalPlayerObject();
        if (obj == null) yield break;
        int score = obj.GetComponent<PlayerController>().Score.Value;
        CloudLeaderboard.Instance?.Submit(score);
    }

    private void ClientCountdownBeep()
    {
        if (State.Value != GameState.Countdown) { lastBeep = -1; return; }
        int sec = Mathf.CeilToInt(TimeLeft);
        if (sec != lastBeep && sec >= 1 && sec <= 3)
        {
            lastBeep = sec;
            Fx.Instance?.Play(Sfx.Beep);
        }
    }

    public static string KindName(CollectibleKind k) => k switch
    {
        CollectibleKind.KristalEmas => "kristal emas",
        CollectibleKind.Bom => "bom",
        CollectibleKind.Petir => "petir",
        CollectibleKind.Perisai => "perisai",
        _ => "kristal",
    };

    // FixedString128Bytes menampung 125 byte UTF-8; teks dipotong agar tidak melebihi.
    private static FixedString128Bytes Fs(string s)
    {
        if (s.Length > 100) s = s.Substring(0, 100);
        return new FixedString128Bytes(s);
    }

    private static float FlatDist(Vector3 a, Vector3 b)
    {
        a.y = 0f; b.y = 0f;
        return Vector3.Distance(a, b);
    }
}
