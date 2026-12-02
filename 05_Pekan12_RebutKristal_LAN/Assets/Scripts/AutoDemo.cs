using System;
using System.Collections;
using System.IO;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

// Mode pengujian otomatis untuk dokumentasi (hanya aktif bila build dijalankan
// dengan argumen -autodemo). Pemain digerakkan otomatis menuju kristal terdekat
// dan tangkapan layar diambil pada momen-momen tertentu.
//   Contoh: RebutKristal -autodemo host -name Irvan -expect 2 -shotdir /path
//           RebutKristal -autodemo client -name Budi -ip 192.168.1.5 -shotdir /path
public class AutoDemo : MonoBehaviour
{
    private string role, shotDir, prefix;
    private int expect;
    private NetworkMenu menu;

    private void Start()
    {
        role = Arg("-autodemo");
        if (role == null) { enabled = false; return; }
        shotDir = Arg("-shotdir") ?? Application.persistentDataPath;
        prefix = Arg("-prefix") ?? role;
        expect = int.TryParse(Arg("-expect"), out int e) ? e : 0;
        Directory.CreateDirectory(shotDir);
        menu = FindAnyObjectByType<NetworkMenu>();
        menu.PlayerNameInput = Arg("-name") ?? role;
        menu.IpInput = Arg("-ip") ?? "127.0.0.1";
        StartCoroutine(role == "host" ? HostRoutine() : ClientRoutine());
    }

    private static string Arg(string key)
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, key);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private void Shot(string name)
    {
        string path = Path.Combine(shotDir, $"{prefix}_{name}.png");
        ScreenCapture.CaptureScreenshot(path);
        string scores = string.Join(", ", PlayerController.All.Select(p => $"{p.DisplayName}={p.Score.Value}"));
        Debug.Log($"[AUTODEMO {prefix}] shot {name} | {scores}");
    }

    private GameManager GM => GameManager.Instance;
    private bool InState(GameState s) => GM != null && GM.IsSpawned && GM.State.Value == s;

    private IEnumerator WaitPlayingUntil(float timeLeft)
    {
        while (!(InState(GameState.Playing) && GM.TimeLeft <= timeLeft) && !InState(GameState.Finished))
            yield return null;
    }

    private IEnumerator CommonRound(int round)
    {
        while (!InState(GameState.Countdown) && !InState(GameState.Playing)) yield return null;
        yield return new WaitForSeconds(0.6f);
        if (round == 1) Shot("r1_countdown");
        yield return WaitPlayingUntil(52f); Shot($"r{round}_t52");
        yield return WaitPlayingUntil(30f); Shot($"r{round}_t30");
        yield return WaitPlayingUntil(8f); Shot($"r{round}_t08");
        while (!InState(GameState.Finished)) yield return null;
        yield return new WaitForSeconds(1.2f);
        Shot($"r{round}_hasil");
    }

    private IEnumerator HostRoutine()
    {
        yield return new WaitForSeconds(1.5f);
        Shot("00_menu");
        yield return new WaitForSeconds(0.5f);
        menu.Connect("host");
        float deadline = Time.time + 40f;
        while (NetworkManager.Singleton.ConnectedClientsIds.Count < expect + 1 && Time.time < deadline)
            yield return null;
        yield return new WaitForSeconds(2f);
        Shot("01_lobi");
        yield return new WaitForSeconds(0.5f);
        GM.ServerStartRound();
        yield return CommonRound(1);
        yield return new WaitForSeconds(4f);
        GM.ServerStartRound();             // ronde kedua: menguji "Main Lagi"
        yield return CommonRound(2);
        yield return new WaitForSeconds(6f);
        Debug.Log($"[AUTODEMO {prefix}] SELESAI");
        Application.Quit();
    }

    private IEnumerator ClientRoutine()
    {
        float delay = float.TryParse(Arg("-delay"), out float d) ? d : 3f;
        yield return new WaitForSeconds(delay);
        Shot("00_menu");
        yield return new WaitForSeconds(0.5f);
        menu.Connect("client");
        while (!NetworkManager.Singleton.IsConnectedClient) yield return null;
        yield return new WaitForSeconds(2.5f);
        Shot("01_lobi");
        yield return CommonRound(1);
        yield return CommonRound(2);
        while (NetworkManager.Singleton.IsConnectedClient) yield return null;
        yield return new WaitForSeconds(1.5f);
        Shot("99_host_tutup");
        Debug.Log($"[AUTODEMO {prefix}] SELESAI");
        Application.Quit();
    }

    // Kemudi otomatis: menuju kristal (bukan bom) terdekat.
    private void Update()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsClient || !nm.IsConnectedClient) return;
        var obj = nm.SpawnManager.GetLocalPlayerObject();
        if (obj == null) return;
        var me = obj.GetComponent<PlayerController>();
        var targets = FindObjectsByType<Collectible>(FindObjectsSortMode.None)
            .Where(c => c.Kind != CollectibleKind.Bom).ToList();
        if (!InState(GameState.Playing) || targets.Count == 0) { me.InputOverride = Vector2.zero; return; }
        Vector3 pos = me.transform.position;
        // Pilih target yang dekat dengan diri sendiri tetapi jauh dari pemain lain,
        // sehingga bot tidak berebut objek yang sama sepanjang waktu.
        var others = PlayerController.All.Where(p => p != me).ToList();
        var target = targets.OrderBy(c =>
        {
            float mine = Vector3.Distance(c.transform.position, pos);
            float rival = others.Count == 0 ? 99f : others.Min(o => Vector3.Distance(c.transform.position, o.transform.position));
            float bonus = c.Kind == CollectibleKind.KristalEmas ? 3f : 0f;
            return mine - 0.8f * Mathf.Min(rival, 8f) - bonus;
        }).First();
        Vector3 dir = target.transform.position - pos; dir.y = 0f;
        // Sedikit acak agar gerak tiap bot berbeda.
        Vector2 v = new Vector2(dir.x, dir.z).normalized;
        v = (v + 0.25f * new Vector2(Mathf.PerlinNoise(Time.time, me.OwnerClientId) - 0.5f,
                                     Mathf.PerlinNoise(me.OwnerClientId, Time.time) - 0.5f)).normalized;
        me.InputOverride = v;
    }
}
