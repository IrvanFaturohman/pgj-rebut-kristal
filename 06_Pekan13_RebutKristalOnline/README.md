# Rebut Kristal Online

Game duel multiplayer 1 lawan 1 lewat **internet** (Tugas Pekan 13, Praktikum Pemrograman Game Berbasis Jaringan).
Pengembangan dari Rebut Kristal (Pekan 12, LAN).

- Unity **6000.3.9f1**, Netcode for GameObjects 2.13.3, Unity Transport 2.7.4, Multiplayer Services 2.5.0
- Unity Cloud project: *Rebut Kristal Online* (Relay region `asia-southeast1`)

## Main lewat internet
1. Buka game, isi nama.
2. **Quick Match** (dipasangkan otomatis), atau **Buat Room Baru** lalu kirim kode room ke teman.
3. Teman mengetik kode room → **Gabung** (atau pilih di Daftar room publik).
4. Keduanya tekan **Siap (R)**. Ronde 60 detik dimulai otomatis.

Kontrol: WASD/panah gerak, Spasi dash, R siap, 1–4 quick chat. Maksimal 2 pemain per room.
Mode LAN (IP + port) masih tersedia di tab LAN.

## Build
Menu **Rebut Kristal → Setup Scene / Build macOS / Build Windows**. Hasil macOS: `Builds/macOS/RebutKristalOnline.app`.
Laporan: `../Laporan/06 - Game Multiplayer Internet - Laporan.pdf`.
