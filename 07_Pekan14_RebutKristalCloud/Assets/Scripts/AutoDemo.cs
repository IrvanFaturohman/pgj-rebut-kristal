using System;
using System.Collections;
using System.IO;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

// Mode pengujian otomatis untuk dokumentasi (hanya aktif bila build dijalankan
// dengan argumen -autodemo). Pemain digerakkan bot menuju kristal / power-up,
// menghindari bom, memakai dash dan quick chat, lalu tangkapan layar diambil
// pada momen-momen tertentu. Koneksi memakai jalur yang sama dengan pemain biasa.
//   host  : -autodemo host   -name Irvan -codefile f.txt -shotdir dir [-rounds 2]
//   client: -autodemo client -name Raya  -codefile f.txt -shotdir dir
//   reject: -autodemo reject -name Sera  -codefile f.txt -shotdir dir  (pemain ke-3)
//   quick : -autodemo quick  -name X -shotdir dir                       (uji Quick Match)
public class AutoDemo : MonoBehaviour
{
    private string role, shotDir, prefix, codeFile;
    private int rounds;
    private NetworkMenu menu;
    private bool botActive;

    private void Start()
    {
        role = Arg("-autodemo");
        if (role == null) { enabled = false; return; }
        shotDir = Arg("-shotdir") ?? Application.persistentDataPath;
        prefix = Arg("-prefix") ?? role;
        codeFile = Arg("-codefile");
        rounds = int.TryParse(Arg("-rounds"), out int r) ? r : 2;
        Directory.CreateDirectory(shotDir);
        menu = FindAnyObjectByType<NetworkMenu>();
        menu.PlayerNameInput = Arg("-name") ?? role;
        if (Arg("-lan") != null) menu.Tab = 1;
        StartCoroutine(role switch
        {
            "host" => HostRoutine(),
            "reject" => RejectRoutine(),
            "quick" => QuickRoutine(),
            _ => ClientRoutine(),
        });
    }

    private static string Arg(string key)
    {
        // Di browser, argumen diambil dari URL: ?autodemo=client&code=ABC123&name=Sera
        if (CloudPlatform.IsWeb) return CloudPlatform.Query(key.TrimStart('-'));
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, key);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private void Shot(string name)
    {
        if (CloudPlatform.IsWeb)
        {
            Debug.Log($"[AUTODEMO {prefix}] momen {name} | " +
                      string.Join(", ", PlayerController.All.Select(p => $"{p.DisplayName}={p.Score.Value}")) +
                      $" | rtt={NetworkMenu.RttText()}ms");
            return;
        }
        string path = Path.Combine(shotDir, $"{prefix}_{name}.png");
        ScreenCapture.CaptureScreenshot(path);
        string scores = string.Join(", ", PlayerController.All.Select(p => $"{p.DisplayName}={p.Score.Value}"));
        Debug.Log($"[AUTODEMO {prefix}] shot {name} | {scores} | t={GM?.TimeLeft:0.0} | fps={fps:0} rtt={NetworkMenu.RttText()}ms");
    }

    private OnlineSession Online => OnlineSession.Instance;
    private GameManager GM => GameManager.Instance;
    private bool InState(GameState s) => GM != null && GM.IsSpawned && GM.State.Value == s;
    private PlayerController Me
    {
        get
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.SpawnManager == null) return null;
            var o = nm.SpawnManager.GetLocalPlayerObject();
            return o != null ? o.GetComponent<PlayerController>() : null;
        }
    }

    private IEnumerator WaitUntilOr(Func<bool> cond, float timeout)
    {
        float end = Time.time + timeout;
        while (!cond() && Time.time < end) yield return null;
    }

    private IEnumerator WaitPlayingUntil(float timeLeft)
    {
        while (!(InState(GameState.Playing) && GM.TimeLeft <= timeLeft) && !InState(GameState.Finished))
            yield return null;
    }

    private IEnumerator PlayRound(int round, bool chatter)
    {
        yield return WaitUntilOr(() => Me != null, 20f);
        yield return new WaitForSeconds(chatter ? 1.0f : 2.0f);
        Me?.RequestReady(true);
        yield return WaitUntilOr(() => InState(GameState.Countdown) || InState(GameState.Playing), 30f);
        yield return new WaitForSeconds(0.6f);
        Shot($"r{round}_countdown");
        botActive = true;
        yield return WaitPlayingUntil(50f); Shot($"r{round}_t50");
        yield return WaitPlayingUntil(30f); Shot($"r{round}_t30");
        if (chatter) Me?.RequestChat(2);
        yield return new WaitForSeconds(0.4f);
        yield return WaitPlayingUntil(22f); Shot($"r{round}_t22");
        yield return WaitPlayingUntil(8f); Shot($"r{round}_t08");
        yield return WaitUntilOr(() => InState(GameState.Finished), 20f);
        botActive = false;
        yield return new WaitForSeconds(0.6f);
        Me?.RequestChat(1);
        yield return new WaitForSeconds(0.8f);
        Shot($"r{round}_hasil");
    }

    private IEnumerator WaitOnlineReady()
    {
        yield return WaitUntilOr(() => Online != null && Online.Ready, 30f);
        if (Online == null || !Online.Ready) Debug.LogError($"[AUTODEMO {prefix}] Layanan online tidak siap: {Online?.Status}");
    }

    private bool Lan => Arg("-lan") != null;

    private IEnumerator HostRoutine()
    {
        if (Lan)
        {
            yield return new WaitForSeconds(1.5f);
            Shot("00_menu");
            menu.ConnectLan("host");
            yield return WaitUntilOr(() => Me != null, 10f);
            if (codeFile != null) File.WriteAllText(codeFile, "LAN");
            yield return HostAfterRoom();
            yield break;
        }
        yield return WaitOnlineReady();
        yield return new WaitForSeconds(1.0f);
        Online.RefreshRooms();
        yield return new WaitForSeconds(2.0f);
        Shot("00_menu");
        menu.OnlineAction("create");
        yield return WaitUntilOr(() => Online.InSession && Online.JoinCode.Length > 0 && Me != null, 30f);
        Debug.Log($"[AUTODEMO {prefix}] ROOM CODE {Online.JoinCode}");
        if (codeFile != null) File.WriteAllText(codeFile, Online.JoinCode);
        yield return new WaitForSeconds(1.5f);
        Shot("01_room_dibuat");
        yield return HostAfterRoom();
    }

    private IEnumerator HostAfterRoom()
    {
        yield return WaitUntilOr(() => PlayerController.All.Count >= 2, 90f);
        yield return new WaitForSeconds(2.5f);
        Me?.RequestChat(0);
        yield return new WaitForSeconds(0.6f);
        Shot("02_lobi");
        // Beri waktu pemain ke-3 mencoba masuk (harus ditolak karena room penuh).
        float waitReject = float.TryParse(Arg("-rejectwait"), out float rw) ? rw : 0f;
        if (waitReject > 0f) yield return new WaitForSeconds(waitReject);
        for (int i = 1; i <= rounds; i++)
        {
            yield return PlayRound(i, true);
            yield return new WaitForSeconds(6f);
        }
        Shot("98_sebelum_tutup");
        menu.Leave();
        yield return new WaitForSeconds(3f);
        Debug.Log($"[AUTODEMO {prefix}] SELESAI");
        Application.Quit();
    }

    private IEnumerator ClientRoutine()
    {
        if (!Lan) yield return WaitOnlineReady();
        string code = Arg("-code");
        float end = Time.time + 120f;
        while (code == null && Time.time < end)
        {
            if (codeFile != null && File.Exists(codeFile)) code = File.ReadAllText(codeFile).Trim();
            yield return new WaitForSeconds(0.5f);
        }
        float delay = float.TryParse(Arg("-delay"), out float d) ? d : 1f;
        yield return new WaitForSeconds(delay);
        menu.CodeInput = Lan ? "" : code ?? "";
        if (!Lan) Online.RefreshRooms();
        yield return new WaitForSeconds(2.5f);
        Shot("00_menu");
        if (Lan) menu.ConnectLan("client");
        else menu.OnlineAction("join", code);
        yield return WaitUntilOr(() => NetworkManager.Singleton.IsConnectedClient && Me != null, 40f);
        yield return new WaitForSeconds(2.5f);
        Shot("02_lobi");
        for (int i = 1; i <= rounds; i++)
            yield return PlayRound(i, false);
        yield return WaitUntilOr(() => !NetworkManager.Singleton.IsListening, 60f);
        yield return new WaitForSeconds(2f);
        Shot("99_host_tutup");
        Debug.Log($"[AUTODEMO {prefix}] SELESAI");
        Application.Quit();
    }

    // Pemain ke-3: melihat daftar room lalu mencoba masuk ke room yang sudah berisi 2 pemain.
    private IEnumerator RejectRoutine()
    {
        if (Lan)
        {
            while (codeFile == null || !File.Exists(codeFile)) yield return new WaitForSeconds(0.5f);
            yield return new WaitForSeconds(float.TryParse(Arg("-delay"), out float ld) ? ld : 8f);
            menu.ConnectLan("client");
            yield return new WaitForSeconds(0.5f);
            yield return WaitUntilOr(() => !NetworkManager.Singleton.IsListening, 20f);
            yield return new WaitForSeconds(1.0f);
            Shot("01_ditolak");
            Debug.Log($"[AUTODEMO {prefix}] Pesan: {menu.Message}");
            yield return new WaitForSeconds(1f);
            Debug.Log($"[AUTODEMO {prefix}] SELESAI");
            Application.Quit();
            yield break;
        }
        yield return WaitOnlineReady();
        string code = null;
        while (code == null)
        {
            if (codeFile != null && File.Exists(codeFile)) code = File.ReadAllText(codeFile).Trim();
            yield return new WaitForSeconds(0.5f);
        }
        float delay = float.TryParse(Arg("-delay"), out float d) ? d : 8f;
        yield return new WaitForSeconds(delay);
        Online.RefreshRooms();
        yield return new WaitForSeconds(3f);
        Shot("00_daftar_room");
        menu.CodeInput = code;
        menu.OnlineAction("join", code);
        yield return WaitUntilOr(() => !Online.Busy && Online.Status != "Online siap", 30f);
        yield return new WaitUntil(() => !Online.Busy);
        yield return new WaitForSeconds(1.0f);
        Shot("01_ditolak");
        Debug.Log($"[AUTODEMO {prefix}] Status: {Online.Status} | InSession={Online.InSession}");
        yield return new WaitForSeconds(1f);
        Debug.Log($"[AUTODEMO {prefix}] SELESAI");
        Application.Quit();
    }

    // Uji Quick Match: dua instance menekan Quick Match lalu otomatis dipasangkan.
    private IEnumerator QuickRoutine()
    {
        yield return WaitOnlineReady();
        float delay = float.TryParse(Arg("-delay"), out float d) ? d : 0f;
        yield return new WaitForSeconds(1f + delay);
        menu.OnlineAction("quick");
        yield return WaitUntilOr(() => Online.InSession && Me != null, 40f);
        Debug.Log($"[AUTODEMO {prefix}] QuickMatch: {Online.Status}, host={NetworkManager.Singleton.IsHost}, kode={Online.JoinCode}");
        yield return WaitUntilOr(() => PlayerController.All.Count >= 2, 60f);
        yield return new WaitForSeconds(3f);
        Shot("quick_lobi");
        Debug.Log($"[AUTODEMO {prefix}] QuickMatch pemain: {PlayerController.All.Count}");
        yield return new WaitForSeconds(4f);
        menu.Leave();
        yield return new WaitForSeconds(2f);
        Debug.Log($"[AUTODEMO {prefix}] SELESAI");
        Application.Quit();
    }

    // ===== Kemudi bot =====
    private float nextDashCheck;
    private float fps = 60f;

    private void Update()
    {
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(0.001f, Time.unscaledDeltaTime), 0.05f);
        var me = Me;
        if (me == null) return;
        if (!botActive || !InState(GameState.Playing)) { me.InputOverride = Vector2.zero; return; }

        Vector3 pos = me.transform.position;
        var all = FindObjectsByType<Collectible>(FindObjectsSortMode.None);
        var bombs = all.Where(c => c.Kind == CollectibleKind.Bom).ToList();
        var targets = all.Where(c => c.Kind != CollectibleKind.Bom || me.Shielded).ToList();
        if (targets.Count == 0) { me.InputOverride = Vector2.zero; return; }

        var rival = PlayerController.All.FirstOrDefault(p => p != me);
        var target = targets.OrderBy(c =>
        {
            float mine = Vector3.Distance(c.transform.position, pos);
            float theirs = rival == null ? 99f : Vector3.Distance(c.transform.position, rival.transform.position);
            float bonus = c.Kind switch
            {
                CollectibleKind.KristalEmas => 3.5f,
                CollectibleKind.Petir => 4f,
                CollectibleKind.Perisai => 3f,
                _ => 0f,
            };
            return mine - 0.6f * Mathf.Min(theirs, 8f) - bonus;
        }).First();

        Vector3 dir = target.transform.position - pos; dir.y = 0f;
        Vector2 v = new Vector2(dir.x, dir.z).normalized;
        // Menjauh dari bom yang dekat (kecuali sedang berperisai).
        if (!me.Shielded)
        {
            foreach (var b in bombs)
            {
                Vector3 away = pos - b.transform.position; away.y = 0f;
                float dist = away.magnitude;
                if (dist < 2.2f) v += new Vector2(away.x, away.z).normalized * (2.2f - dist) * 1.5f;
            }
        }
        v += 0.25f * new Vector2(Mathf.PerlinNoise(Time.time, me.OwnerClientId) - 0.5f,
                                 Mathf.PerlinNoise(me.OwnerClientId, Time.time) - 0.5f);
        me.InputOverride = v.normalized;

        // Dash bila target masih jauh dan dash sudah siap.
        if (Time.time > nextDashCheck)
        {
            nextDashCheck = Time.time + 0.5f;
            if (me.DashCooldownLeft <= 0f && dir.magnitude > 5f && UnityEngine.Random.value < 0.5f) me.RequestDash();
        }
    }
}
