using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

public enum GameState { Lobby = 0, Countdown = 1, Playing = 2, Finished = 3 }

// Pengatur ronde (objek jaringan yang diletakkan di scene).
// Semua aturan dijalankan di server: waktu 60 detik, kemunculan objek,
// pengambilan objek, skor, dan penentuan pemenang.
public class GameManager : NetworkBehaviour
{
    public const float ArenaHalfSize = 9f;
    public const float RoundSeconds = 60f;
    public const float CountdownSeconds = 3f;
    public const float PickupRadius = 1.0f;
    public const float BombLifetime = 8f;   // bom hilang sendiri setelah 8 detik

    public static GameManager Instance { get; private set; }

    public GameObject KristalPrefab;
    public GameObject KristalEmasPrefab;
    public GameObject BomPrefab;

    public NetworkVariable<GameState> State = new(GameState.Lobby);
    public NetworkVariable<double> StartTime = new(0);   // waktu server saat ronde mulai
    public NetworkVariable<double> EndTime = new(0);     // waktu server saat ronde berakhir
    public NetworkVariable<int> Round = new(0);
    public NetworkVariable<FixedString128Bytes> ResultText = new(default);

    private readonly List<Collectible> active = new();
    private readonly Dictionary<Collectible, float> spawnedAt = new();
    private float nextSpawnTime;

    // Riwayat kejadian untuk HUD (diisi lewat RPC di semua client).
    public readonly List<(string text, Color color, float time)> Feed = new();

    private void Awake() { Instance = this; }

    public override void OnNetworkDespawn()
    {
        active.Clear();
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

    // ===== Connection approval: semua pemain diterima (tanpa batas jumlah) =====

    public static void ApprovalCheck(NetworkManager.ConnectionApprovalRequest req,
                                     NetworkManager.ConnectionApprovalResponse res)
    {
        res.Approved = true;
        res.CreatePlayerObject = true;
        res.Position = SpawnPointFor(req.ClientNetworkId);
        res.Rotation = Quaternion.identity;
        Debug.Log($"[Server] Koneksi client {req.ClientNetworkId} diterima");
    }

    // Titik muncul di lingkaran dengan sudut emas (137,5 derajat) sehingga
    // berapa pun jumlah pemainnya posisinya tidak saling bertumpuk.
    public static Vector3 SpawnPointFor(ulong clientId)
    {
        float angle = clientId * 137.5f * Mathf.Deg2Rad;
        float radius = 3f + (clientId % 3) * 2f;
        return new Vector3(Mathf.Cos(angle) * radius, 1f, Mathf.Sin(angle) * radius);
    }

    // ===== Alur ronde (server) =====

    public void ServerStartRound()
    {
        if (!IsServer) return;
        if (State.Value == GameState.Countdown || State.Value == GameState.Playing) return;

        ClearCollectibles();
        foreach (var p in PlayerController.All)
            p.ServerResetForRound(SpawnPointFor(p.OwnerClientId));

        Round.Value++;
        ResultText.Value = default;
        StartTime.Value = Now + CountdownSeconds;
        EndTime.Value = StartTime.Value + RoundSeconds;
        State.Value = GameState.Countdown;
        AnnounceRpc(Fs($"Ronde {Round.Value} dimulai, {PlayerController.All.Count} pemain"), 0);
        Debug.Log($"[Server] Ronde {Round.Value} dimulai dengan {PlayerController.All.Count} pemain");
    }

    private void Update()
    {
        if (!IsSpawned || !IsServer) return;

        if (State.Value == GameState.Countdown && Now >= StartTime.Value)
        {
            State.Value = GameState.Playing;
            for (int i = 0; i < TargetCount(); i++) SpawnCollectible();
        }

        if (State.Value != GameState.Playing) return;

        CheckPickups();

        if (active.Count < TargetCount() && Time.time >= nextSpawnTime)
        {
            SpawnCollectible();
            nextSpawnTime = Time.time + 0.4f;
        }

        if (Now >= EndTime.Value) EndRound();
    }

    // Jumlah objek di arena menyesuaikan jumlah pemain.
    private int TargetCount() => Mathf.Min(4 + 2 * PlayerController.All.Count, 30);

    private void SpawnCollectible()
    {
        float r = Random.value;
        GameObject prefab = r < 0.70f ? KristalPrefab : r < 0.85f ? KristalEmasPrefab : BomPrefab;

        Vector3 pos = Vector3.zero;
        float b = ArenaHalfSize - 1f;
        for (int attempt = 0; attempt < 20; attempt++)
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
        for (int i = active.Count - 1; i >= 0; i--)
        {
            var c = active[i];
            if (c == null || !c.IsSpawned) { active.RemoveAt(i); continue; }

            // Bom yang tidak tersentuh akan hilang agar arena tidak penuh bom.
            if (c.Kind == CollectibleKind.Bom && Time.time - spawnedAt[c] > BombLifetime)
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

            taker.ServerAddScore(c.Points);
            string sign = c.Points > 0 ? "+" : "";
            AnnounceRpc(Fs($"{taker.DisplayName} {sign}{c.Points} ({KindName(c.Kind)})"), (int)taker.OwnerClientId + 1);
            Debug.Log($"[Server] {taker.DisplayName} (client {taker.OwnerClientId}) mengambil {c.Kind} " +
                      $"{sign}{c.Points} -> skor {taker.Score.Value}");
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
            var winners = ranking.Where(p => p.Score.Value == top).Select(p => p.DisplayName).ToList();
            text = winners.Count > 1
                ? $"Seri! {string.Join(", ", winners)} ({top} poin)"
                : $"Pemenang: {winners[0]} ({top} poin)";
        }
        ResultText.Value = Fs(text);
        AnnounceRpc(Fs($"Waktu habis! {text}"), 0);
        Debug.Log($"[Server] Ronde {Round.Value} selesai. {text}. Skor: " +
                  string.Join(", ", ranking.Select(p => $"{p.DisplayName}={p.Score.Value}")));
    }

    private void ClearCollectibles()
    {
        foreach (var c in active)
            if (c != null && c.IsSpawned) c.NetworkObject.Despawn(true);
        active.Clear();
        spawnedAt.Clear();
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void AnnounceRpc(FixedString128Bytes text, int colorIndex)
    {
        Color col = colorIndex == 0 ? Color.white
            : PlayerController.Palette[(colorIndex - 1) % PlayerController.Palette.Length];
        Feed.Add((text.ToString(), col, Time.time));
        if (Feed.Count > 5) Feed.RemoveAt(0);
    }

    public static string KindName(CollectibleKind k) => k switch
    {
        CollectibleKind.KristalEmas => "kristal emas",
        CollectibleKind.Bom => "bom",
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
