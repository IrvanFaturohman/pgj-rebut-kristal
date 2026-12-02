# Rebut Kristal: Praktikum Pemrograman Game Berbasis Jaringan

Tugas kelompok Praktikum Pemrograman Game Berbasis Jaringan, PENS (dosen: Zakha Maisat Eka Darmawan).

**Kelompok:** Irvan Faturohman (5224600093), Muhammad Raya Ramadan (5224600110), Mirabilis Sera Alym Maqomy (5224600119)

**Main langsung di browser:** https://irvanfaturohman.github.io/rebut-kristal-cloud/

## Isi repo

| Folder | Tugas | Ringkasan |
|---|---|---|
| `05_Pekan12_RebutKristal_LAN/` | 05: Game Multiplayer, Jaringan LAN | Pemain berebut kristal di satu arena selama 60 detik, lewat LAN (IP + port), jumlah pemain tidak dibatasi |
| `06_Pekan13_RebutKristalOnline/` | 06: Game Multiplayer, Jaringan Internet | Main lewat internet (Unity Relay + Lobby), maksimal 2 pemain, visual dan fitur baru (dash, power-up, ready, quick chat, quick match) |
| `07_Pekan14_RebutKristalCloud/` | 07: Cloud Gaming | Versi WebGL di GitHub Pages: tanpa instal, link undangan `?room=KODE`, leaderboard global di cloud |
| `Laporan/` | Semua | PDF laporan tiap tugas |

## Cara membuka project
1. Install **Unity 6000.3.9f1** lewat Unity Hub. Untuk build Windows atau WebGL, tambahkan modul *Windows Build Support* atau *WebGL Build Support*.
2. Clone repo: `git clone https://github.com/IrvanFaturohman/pgj-rebut-kristal.git`
3. Di Unity Hub pilih **Add → Add project from disk**, lalu pilih salah satu folder project (misalnya `06_Pekan13_RebutKristalOnline`). Saat pertama dibuka, Unity akan mengunduh package dan membangun ulang folder `Library/`, jadi butuh beberapa menit.
4. Buka scene utama di `Assets/Scenes/`, lalu tekan Play. Menu **Rebut Kristal** di bagian atas editor berisi Setup Scene dan Build.

Catatan:
- Project 06 dan 07 memakai Unity Gaming Services (Authentication, Lobby/Relay, Leaderboards) yang terhubung ke Unity Cloud project *Rebut Kristal Online*. Game tetap bisa dijalankan dan dimainkan online tanpa akses dashboard. Akses dashboard (melihat Relay atau leaderboard) hanya perlu kalau ingin mengubah pengaturan layanan.
- Folder `Library/`, `Builds/`, dan `Logs/` tidak ikut di-commit. Semuanya dibuat ulang otomatis oleh Unity atau lewat menu Build.

## Kontrol
WASD/panah: gerak · Spasi: dash · R: siap · 1–4: quick chat (06 dan 07)
