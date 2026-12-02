using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;

// Multiplayer lewat internet memakai Unity Gaming Services:
//  - Authentication : login anonim agar setiap pemain punya Player ID.
//  - Lobby (Sessions): membuat room, kode room, daftar room publik, quick match.
//  - Relay           : jalur data lewat server relay Unity, sehingga host tidak perlu
//                      IP publik maupun port forwarding.
// SDK Multiplayer Services otomatis memanggil StartHost/StartClient pada NetworkManager.
public class OnlineSession : MonoBehaviour
{
    public static OnlineSession Instance { get; private set; }

    // Versi cloud: semua platform memakai Relay lewat WebSocket aman (WSS),
    // sehingga pemain di browser dan pemain di aplikasi desktop bisa satu room.
    public RelayProtocol Protocol = RelayProtocol.WSS;
    // Region server Relay terdekat dengan pemain (Singapura). Kosongkan untuk pilih otomatis (QoS).
    public string Region = "asia-southeast1";
    public string ActiveRegion { get; private set; } = "";

    public string Status { get; private set; } = "Menghubungkan ke layanan online...";
    public string JoinCode { get; private set; } = "";
    public string PlayerId { get; private set; } = "";
    public bool Ready { get; private set; }
    public bool Busy { get; private set; }
    public bool InSession => session != null;
    public ISession Session => session;
    public IList<ISessionInfo> RoomList { get; private set; } = new List<ISessionInfo>();
    public bool RoomListLoaded { get; private set; }

    private ISession session;

    private void Awake() { Instance = this; }

    private async void Start()
    {
        var nm = NetworkManager.Singleton;
        // Bila koneksi Netcode berhenti (diputus host / gagal), keluar juga dari session.
        nm.OnClientStopped += wasHost => { if (session != null) { var t = LeaveInternal("Terputus dari room"); } };
        await Init();
    }

    public async Task Init()
    {
        try
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                // Profil acak per jalannya aplikasi: dua instance di satu komputer /
                // dua tab browser tetap dianggap pemain yang berbeda.
                var options = new InitializationOptions();
                options.SetProfile("p" + Guid.NewGuid().ToString("N").Substring(0, 12));
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            PlayerId = AuthenticationService.Instance.PlayerId;
            Ready = true;
            Status = "Online siap";
            Debug.Log($"[Online] Login anonim berhasil, PlayerId={PlayerId}");
        }
        catch (Exception e)
        {
            Status = "Gagal masuk layanan online (cek koneksi internet)";
            Debug.LogException(e);
        }
    }

    private SessionOptions BuildOptions(string region)
    {
        ActiveRegion = string.IsNullOrEmpty(region) ? "otomatis" : region;
        return new SessionOptions
        {
            MaxPlayers = GameManager.MaxPlayers,     // batas pemain di level Lobby
            IsPrivate = false,
            Name = $"Room {NetworkMenu.LocalPlayerName}",
        }
        .WithPlayerName()
        .WithRelayNetwork(new RelayNetworkOptions(string.IsNullOrEmpty(region) ? null : region))
        .WithNetworkOptions(new NetworkOptions { RelayProtocol = Protocol });
    }

    private async Task<bool> SetPlayerName()
    {
        try
        {
            string n = NetworkMenu.LocalPlayerName.Replace(" ", "_");
            if (n.Length > 40) n = n.Substring(0, 40);
            await AuthenticationService.Instance.UpdatePlayerNameAsync(n);
        }
        catch (Exception e) { Debug.LogWarning("[Online] Nama pemain tidak bisa disimpan: " + e.Message); }
        return true;
    }

    private void PrepareNetwork()
    {
        var nm = NetworkManager.Singleton;
        var utp = nm.GetComponent<UnityTransport>();
        utp.UseWebSockets = Protocol == RelayProtocol.WSS;
        utp.UseEncryption = false;     // enkripsi diatur oleh Relay (DTLS/WSS)
        nm.ConnectionApprovalCallback = GameManager.ApprovalCheck;
    }

    // Host: membuat room baru. SDK membuat alokasi Relay lalu memulai Host.
    public async void CreateRoom() => await Run("Membuat room...", async () =>
    {
        try { session = await MultiplayerService.Instance.CreateSessionAsync(BuildOptions(Region)); }
        catch (SessionException e) when (!string.IsNullOrEmpty(Region) && e.Error != SessionError.RateLimitExceeded)
        {
            // Region tidak tersedia: biarkan layanan memilih region terbaik.
            Debug.LogWarning($"[Online] Region {Region} gagal ({e.Message}), memakai region otomatis");
            session = await MultiplayerService.Instance.CreateSessionAsync(BuildOptions(null));
        }
        return "Room dibuat";
    });

    // Client: bergabung memakai kode room. SDK memulai Client lewat Relay.
    public async void JoinRoom(string code)
    {
        code = (code ?? "").Trim().ToUpperInvariant();
        if (code.Length == 0) { Status = "Isi kode room dulu"; return; }
        await Run($"Bergabung ke room {code}...", async () =>
        {
            session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code);
            return "Bergabung ke room";
        });
    }

    public async void JoinRoomById(string id, string name) => await Run($"Bergabung ke {name}...", async () =>
    {
        session = await MultiplayerService.Instance.JoinSessionByIdAsync(id);
        return "Bergabung ke room";
    });

    // Quick match: masuk ke room publik yang masih kosong, atau membuat room baru.
    public async void QuickMatch() => await Run("Mencari lawan...", async () =>
    {
        session = await MultiplayerService.Instance.MatchmakeSessionAsync(
            new QuickJoinOptions { CreateSession = true, Timeout = TimeSpan.FromSeconds(4) }, BuildOptions(Region));
        return session.IsHost ? "Belum ada lawan, room baru dibuat" : "Lawan ditemukan";
    });

    // Daftar room publik yang masih punya slot.
    public async void RefreshRooms()
    {
        if (!Ready || Busy) return;
        try
        {
            var result = await MultiplayerService.Instance.QuerySessionsAsync(new QuerySessionsOptions { Count = 6 });
            RoomList = result.Sessions;
            RoomListLoaded = true;
            Debug.Log($"[Online] Daftar room: {RoomList.Count} room");
        }
        catch (Exception e)
        {
            Status = "Gagal memuat daftar room";
            Debug.LogException(e);
        }
    }

    private async Task Run(string busyText, Func<Task<string>> action)
    {
        if (!Ready || Busy || session != null) return;
        Busy = true;
        Status = busyText;
        try
        {
            await SetPlayerName();
            PrepareNetwork();
            Status = await action();
            JoinCode = session?.Code ?? "";
            if (session != null)
            {
                session.Deleted += () => { Debug.Log("[Online] Room dihapus oleh host"); session = null; JoinCode = ""; };
                session.PlayerJoined += id => Debug.Log($"[Online] Pemain {id} bergabung ke session");
                Debug.Log($"[Online] {Status}. Kode={JoinCode} Host={session.IsHost} Pemain={session.PlayerCount}/{session.MaxPlayers} Region={(session.IsHost ? ActiveRegion : "(ikut host)")}");
            }
        }
        catch (SessionException e)
        {
            session = null;
            Status = FriendlyError(e);
            Debug.LogWarning($"[Online] {Status} ({e.Error}): {e.Message}");
        }
        catch (Exception e)
        {
            session = null;
            Status = "Gagal: " + e.Message;
            Debug.LogException(e);
        }
        Busy = false;
    }

    private static string FriendlyError(SessionException e)
    {
        string m = (e.Message + " " + e.InnerException?.Message).ToLowerInvariant();
        if (m.Contains("full")) return $"Room penuh (maksimal {GameManager.MaxPlayers} pemain)";
        if (m.Contains("not found") || e.Error == SessionError.SessionNotFound) return "Room tidak ditemukan (cek kode)";
        if (m.Contains("rate")) return "Terlalu sering mencoba, tunggu sebentar";
        return "Gagal: " + e.Error;
    }

    public async void Leave() => await LeaveInternal("Keluar dari room");

    private async Task LeaveInternal(string text)
    {
        var s = session;
        session = null;
        JoinCode = "";
        if (s != null)
        {
            try { await s.LeaveAsync(); }
            catch (Exception e) { Debug.LogWarning("[Online] Leave: " + e.Message); }
        }
        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsListening) nm.Shutdown();
        Status = text;
        Debug.Log("[Online] " + text);
    }

    private void OnApplicationQuit()
    {
        if (session != null) _ = session.LeaveAsync();
    }
}
