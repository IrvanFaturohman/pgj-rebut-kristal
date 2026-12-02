# Rebut Kristal

Game multiplayer LAN (Tugas Pekan 12, Praktikum Pemrograman Game Berbasis Jaringan).
Pemain berebut kristal di satu arena selama 60 detik; skor tertinggi menang.

- Unity **6000.3.9f1**
- Netcode for GameObjects 2.13.3, Unity Transport 2.7.4

## Membuka di Windows
1. Install Unity 6000.3.9f1 lewat Unity Hub (centang **Windows Build Support (Mono)** bila ingin build `.exe`).
2. Unity Hub → **Add → Add project from disk** → pilih folder repo ini. Import pertama butuh beberapa menit.
3. Buka scene `Assets/Scenes/Arena.unity`, tekan Play.
4. Build: menu **Rebut Kristal → Build Windows** (hasil di `Builds/Windows/RebutKristal.exe`).

## Main via LAN
- Host: isi nama → **Buat Room (Host)**. IP LAN tampil di panel kiri atas.
- Client: isi IP host dan port `7777` → **Gabung (Client)**.
- Host menekan **Mulai Ronde**. Kontrol: WASD / tombol panah.
- Kristal +1, Kristal emas +3, Bom −2. Jika tidak bisa terhubung, izinkan aplikasi / UDP 7777 di firewall.

Laporan: `../Laporan/05 - Game Multiplayer LAN - Laporan.pdf`.
