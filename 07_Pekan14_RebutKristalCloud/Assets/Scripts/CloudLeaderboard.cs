using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Services.Leaderboards;
using UnityEngine;

// Papan peringkat global yang disimpan di cloud (Unity Gaming Services - Leaderboards).
// Setiap pemain mengirim skornya sendiri di akhir ronde; layanan menyimpan skor terbaik
// tiap pemain (strategi "Best score") dan mengurutkannya dari yang tertinggi.
public class CloudLeaderboard : MonoBehaviour
{
    public const string LeaderboardId = "skor_tertinggi";
    public static CloudLeaderboard Instance { get; private set; }

    public readonly List<(int rank, string name, int score, bool me)> Top = new();
    public int? MyRank { get; private set; }
    public int? MyBest { get; private set; }
    public bool Loaded { get; private set; }
    public string Status { get; private set; } = "";
    private bool busy;
    private float nextAutoRefresh;

    private void Awake() { Instance = this; }

    private void Update()
    {
        // Muat otomatis setelah login layanan online berhasil, lalu perbarui tiap 30 detik di menu.
        var online = OnlineSession.Instance;
        if (online == null || !online.Ready || busy) return;
        if (Time.time >= nextAutoRefresh)
        {
            nextAutoRefresh = Time.time + 30f;
            Refresh();
        }
    }

    public static string CleanName(string playerName)
    {
        if (string.IsNullOrEmpty(playerName)) return "Pemain";
        int hash = playerName.LastIndexOf('#');
        if (hash > 0) playerName = playerName.Substring(0, hash);    // buang akhiran #1234
        return playerName.Replace('_', ' ');
    }

    public async void Refresh()
    {
        var online = OnlineSession.Instance;
        if (online == null || !online.Ready || busy) return;
        busy = true;
        try
        {
            var page = await LeaderboardsService.Instance.GetScoresAsync(LeaderboardId, new GetScoresOptions { Limit = 5 });
            Top.Clear();
            foreach (var e in page.Results)
                Top.Add((e.Rank + 1, CleanName(e.PlayerName), (int)e.Score, e.PlayerId == online.PlayerId));
            try
            {
                var mine = await LeaderboardsService.Instance.GetPlayerScoreAsync(LeaderboardId);
                MyRank = mine.Rank + 1;
                MyBest = (int)mine.Score;
            }
            catch { MyRank = null; MyBest = null; }      // belum pernah mengirim skor
            Loaded = true;
            Status = "";
        }
        catch (Exception e)
        {
            Status = "Papan peringkat tidak dapat dimuat";
            Debug.LogWarning("[Leaderboard] " + e.Message);
        }
        busy = false;
    }

    public async void Submit(int score)
    {
        var online = OnlineSession.Instance;
        if (online == null || !online.Ready) return;
        try
        {
            var entry = await LeaderboardsService.Instance.AddPlayerScoreAsync(LeaderboardId, score);
            MyRank = entry.Rank + 1;
            MyBest = (int)entry.Score;
            Debug.Log($"[Leaderboard] Skor {score} dikirim. Skor terbaik {MyBest}, peringkat global #{MyRank}");
            nextAutoRefresh = 0f;
        }
        catch (Exception e)
        {
            Status = "Skor gagal dikirim ke cloud";
            Debug.LogWarning("[Leaderboard] " + e.Message);
        }
    }

    public string MySummary() =>
        MyBest.HasValue ? $"Skor terbaik Anda: {MyBest} · peringkat global #{MyRank}" : "";

    public IEnumerable<string> Lines() =>
        Top.Select(t => $"{t.rank}. {(t.me ? "<color=#ffd54a>" : "")}{t.name}{(t.me ? " (Anda)</color>" : "")}  -  {t.score}");
}
