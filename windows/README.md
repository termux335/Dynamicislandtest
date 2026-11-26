# Dynamic Island — Windows (beta, 0.6.0-beta)

Kapsul mengambang di tengah atas layar, 30–480 px tergantung state. Windows tidak
punya notch, jadi kapsul selalu melayang 8 px dari tepi atas.

> **Status: beta publik (0.6.0-beta).** Fitur Tahap 1–4, 5a, 5b, dan 5c sudah
> masuk; rekaman layar belum termasuk. Build belum ditandatangani, jadi Windows SmartScreen
> bisa menampilkan peringatan saat pertama dijalankan. Angka versi ada di
> `Directory.Build.props` (satu sumber untuk semua proyek), tampil di kaki jendela
> Pengaturan, dan dicatat di log saat app mulai. Format berkas pengaturan masih
> boleh berubah antar rilis beta.
>
> Proyek ini MIT, punya CI (build + tes + publish) di `.github/workflows/ci.yml`,
> dan rilis bertag menghasilkan zip + checksum lewat `release.yml`.

Tahap 1: overlay, antrean prioritas, transisi state, event palsu, notifikasi
Windows (dengan izin), dan rapat lewat status mikrofon.
Tahap 2: acara kalender berikutnya, progres live (unduhan dan pesanan), baterai,
perangkat terpasang, file shelf, serta mode ringkas/standar.
Tahap 3 (sebagian): dua kapsul + promosi, penempatan adaptif, timer asli,
Now Playing sungguhan, aksi cepat tekan-tahan, gestur gulir, pengaturan
tersimpan, serta kustomisasi (bahasa, Mode Kocak, aksen, posisi, prioritas).

Ditambah: onboarding saat pertama jalan, jendela pengaturan, mulai otomatis
saat login, dan pemasangan tanpa admin lewat `Scripts/install.ps1`.

## Menjalankan

Butuh Windows 10 versi 2004 (build 19041) atau lebih baru dan .NET SDK 8 (atau
lebih baru; proyek menargetkan .NET 8). Build 19041 dipakai untuk API Now
Playing bawaan Windows.

```
cd windows
dotnet build
dotnet test
dotnet run --project DynamicIsland.App
```

### Memasang untuk dipakai sehari-hari

```
powershell -ExecutionPolicy Bypass -File windows\Scripts\install.ps1 -Launch
```

Skrip itu menerbitkan build Release (win-x64) lalu menyalinnya ke
`%LOCALAPPDATA%\Programs\DynamicIsland`, membuat pintasan **Dynamic Island** di
menu Start, dan menutup instance lama yang masih jalan. Tanpa hak admin, tanpa
installer pihak ketiga. Tambahkan `-SelfContained` bila mesin tujuan tidak punya
.NET 8 Desktop Runtime (ukuran jadi sekitar 150 MB).

```
powershell -ExecutionPolicy Bypass -File windows\Scripts\uninstall.ps1            # cabut, simpan pengaturan
powershell -ExecutionPolicy Bypass -File windows\Scripts\uninstall.ps1 -PurgeSettings
```

Tanpa SDK: unduh zip rilis, ekstrak ke folder mana pun, lalu jalankan
`DynamicIsland.App.exe`. Varian `-selfcontained` tidak butuh .NET 8 Desktop
Runtime; varian biasa hanya sekitar 2 MB. Setiap zip punya pasangan `.sha256`
untuk memeriksa unduhan (`Get-FileHash .\DynamicIsland-*.zip -Algorithm SHA256`).

Membuat paket itu sendiri di mesin lokal (tes dijalankan dulu, lalu zip dan
checksum ditulis ke `dist/`):

```
powershell -ExecutionPolicy Bypass -File windows\Scripts\release.ps1
powershell -ExecutionPolicy Bypass -File windows\Scripts\release.ps1 -SelfContained
```

Tambahkan `-GitHubToken $env:GITHUB_TOKEN` untuk langsung mengunggah zip dan
checksum ke GitHub Release `v<versi>` (token perlu izin **Contents: write**).
Rilis dibuat dari commit yang sedang dipakai bila belum ada, dan aset dengan
nama sama diganti, jadi skrip boleh dijalankan ulang.

Kapsul langsung muncul dalam bentuk idle (titik oranye kecil). App berjalan tanpa
ikon Dock/taskbar. Klik kanan kapsul untuk menu **Mode tampilan**, **Dua
kapsul**, **Penempatan otomatis**, **Aksi cepat**, **Timer**, **Shelf berkas**,
dan **Keluar**.

Demo tanpa skrip: `dotnet run --project DynamicIsland.App -- --demo`
atau set `ISLAND_DEMO=1`. Dua kapsul bisa langsung dinyalakan dengan
`ISLAND_SECONDARY=1` (sama dengan mencentang **Dua kapsul** di menu).

## Tahap 4: mode tidak mengganggu

Kapsul sadar konteks dan bisa menyingkir sendiri. Deteksi memakai
`SHQueryUserNotificationState`, window depan, dan status mikrofon — **tanpa**
injeksi proses, DLL ke game, atau hook DirectX, jadi aman dari anti-cheat.

| Konteks | Terdeteksi dari | Bawaan |
|---|---|---|
| Game layar penuh | Window depan menutup layar + proses game, atau status D3D Windows | Redup 40%, kapsul minimal, tembus klik, hanya peringatan kritis. Kembali normal 3 detik setelah keluar |
| Video layar penuh | Peramban F11 atau status `QUNS_BUSY` | Redup dan ciut |
| Rapat | Mikrofon dipakai aplikasi lain | Redup dan ciut, tombol mic tetap berfungsi |
| Berbagi layar | Saklar menu **Mode berbagi layar aman** atau `ISLAND_SCREEN_SHARE=1` | Isi notifikasi disembunyikan; hanya “Ada pesan baru” |
| Presentasi | Mode presentasi Windows | Redup, isi notifikasi disembunyikan |

Tingkat respons bisa diganti per konteks dan per aplikasi di `settings.json`
(`Context`), termasuk posisi aman, opacity, dan mode tampilan. Zona terlarang
per game dan posisi terakhir disimpan di
`%APPDATA%\DynamicIsland\app-profiles.json`.

Penempatan aman mencoba **tengah atas → kiri atas → kanan atas → tengah bawah**,
melewati zona terlarang, dan bergeser maksimal 48 px saat kursor mendekat 80 px.

### Uji manual konteks

```powershell
$env:ISLAND_CONTEXT = 'game'      # game | video | meeting | share | presentation | normal
$env:ISLAND_SCREEN_SHARE = '1'    # paksa mode berbagi layar aman
```

Konteks dipoll tiap 2 detik; game ditahan 3 detik setelah keluar. Semua transisi
dicatat di `%TEMP%\dynamic-island.log`.

### Kontrol tanpa keluar dari game

| Pintasan | Aksi |
|---|---|
| `Ctrl+Alt+Spasi` | Putar/jeda musik |
| `Ctrl+Alt+N` | Lagu berikutnya |
| `Ctrl+Alt+M` | Bisukan/nyalakan mikrofon |

Umpan balik singkat muncul di kapsul. Jika Windows menolak mendaftarkan
pintasan (sudah dipakai app lain), alasannya masuk log dan app tetap jalan.

### Modul Tahap 4

| Modul | Saklar | Catatan |
|---|---|---|
| Mode tidak mengganggu | Menu klik kanan / Pengaturan | Bisa dimatikan; kapsul kembali normal seketika |
| Berbagi layar aman | Menu klik kanan / Pengaturan | Deteksi berbagi layar manual karena Windows tidak punya API publik untuk itu |
| Jadwal salat | Pengaturan | Dihitung lokal (Subuh -20°, Isya -18°), tanpa internet; koordinat Jakarta |
| Cuaca BMKG | Pengaturan (izin internet diminta saat dinyalakan) | **Mati bawaan**; butuh kode `WeatherAdm4` di `settings.json` |
| Pengingat kebiasaan | Pengaturan | Minum 45 menit, istirahat mata 20 menit, layar 2 jam; varian Mode Kocak |
| Skenario otomatis | Otomatis | Rapat (mic + durasi), belajar (tahan notifikasi, saklar menu), charging malam (jam) |
| Pelindung OLED | Pengaturan | Geser 2 px tiap 4 menit, redup setelah idle 60 detik, sembunyi setelah 10 menit |

### Pemakaian CPU

Di dalam game atau saat tersembunyi, target di bawah 1% CPU. Ukur dengan build
yang sedang berjalan:

```powershell
powershell -ExecutionPolicy Bypass -File windows\Scripts\measure-cpu.ps1 -Seconds 60
```

### Izin dan data Tahap 4

- Status notifikasi Windows (`SHQueryUserNotificationState`) dan window depan:
  tanpa izin, tanpa membaca isi aplikasi lain.
- `GetLastInputInfo` untuk pelindung OLED: hanya **waktu** input terakhir, bukan
  isi ketikan atau tombol.
- Jadwal salat: koordinat bawaan Jakarta, dihitung di perangkat, tanpa jaringan.
- Cuaca BMKG: satu permintaan HTTPS ke `api.bmkg.go.id` saat modul dinyalakan;
  mati secara bawaan dan bisa dimatikan lagi kapan saja.
- Profil aplikasi: hanya nama proses, posisi, opacity, dan tingkat respons.

## Tahap 5a: modul harian

Semua modul di bawah punya saklar sendiri di **Pengaturan** atau menu klik kanan,
meminta izin hanya saat dinyalakan, dan tidak boleh menjatuhkan modul lain.

| Modul | Saklar | Perilaku |
|---|---|---|
| Riwayat clipboard | Pengaturan (mati bawaan) | 30 entri terakhir, 24 jam, hanya di memori. Password, token, API key, OTP/PIN, JWT, dan nomor kartu (Luhn) disamarkan sebelum disimpan. Gambar disalin dibaca dengan OCR Windows bila tersedia |
| Command palette | **Ctrl+Alt+V** (bisa dimatikan) | Hitungan (`15% dari 240 ribu`), konversi satuan offline, pencarian clipboard, dan pintasan aplikasi. Enter menyalin hasil atau membuka pintasan |
| Cermin kamera | Pengaturan (mati bawaan) | Pratinjau singkat dengan indikator kamera aktif. Kamera mati saat jendela ditutup atau kapsul menciut. Tidak ada gambar disimpan |
| Tampilan volume/kecerahan | Pengaturan (mati bawaan) | Kapsul menampilkan volume (Core Audio) dan kecerahan (DDC/CI). OSD bawaan Windows tetap ada; modul ini bisa dimatikan |
| Pintasan aplikasi | `shortcuts.json` lewat menu | Maksimal 24 path/URL yang didaftarkan sendiri, tampil sebagai tombol kecil di kartu expanded dan bisa dicari di palette. Tidak ada eksekusi dari sumber luar |

### Uji manual

```powershell
$env:ISLAND_CLIPBOARD = '1'   # nyalakan riwayat clipboard tanpa mengubah pengaturan
$env:ISLAND_OSD = '1'         # tampilkan OSD kapsul
$env:ISLAND_MIRROR = '1'      # izinkan cermin kamera dari menu
```

Salin teks, nomor kartu, atau gambar, lalu buka palette dengan **Ctrl+Alt+V** dan
cari isinya. Nomor kartu dan token harus muncul dalam bentuk tersamarkan; isi
asli tidak pernah masuk riwayat.

### Izin dan data Tahap 5a

- Clipboard: listener Windows biasa (`AddClipboardFormatListener`), bukan hook
  keyboard. Riwayat hanya di memori dan hilang saat app ditutup. OCR memakai
  mesin OCR Windows di perangkat; tidak ada unggahan.
- Kamera: izin Windows (Pengaturan → Privasi → Kamera → aplikasi desktop).
  Kamera hanya hidup selama jendela pratinjau terbuka.
- Volume/kecerahan: membaca level audio dan DDC/CI monitor; tidak merekam suara
  atau layar.
- Palette: kalkulator dan konversi satuan sepenuhnya offline. Tidak ada kurs yang
  butuh internet.
- Pintasan: hanya path/URL yang Anda tulis di `shortcuts.json`.

### Batasan

- OSD bawaan Windows tidak bisa dimatikan tanpa hook, jadi tampilan ini
  mendampingi, bukan menggantikan sepenuhnya.
- OCR bergantung pada paket bahasa Windows; bila tidak tersedia, gambar tetap
  disimpan dan alasannya masuk log.
- Kecerahan hanya tersedia pada monitor yang mendukung DDC/CI.
- Riwayat clipboard tidak disimpan antar sesi.

## Tahap 5b: produktivitas dan aksesibilitas

| Modul | Saklar | Perilaku |
|---|---|---|
| Catatan & snippet | Pengaturan | Tersimpan lokal di `notes.json`. Tambah lewat palette dengan `catat …`, cari, lalu Enter untuk menyalin. Maksimal 100 catatan |
| Catatan suara | Pengaturan + menu | Satu ucapan dengan pengenalan suara di perangkat; teks bisa diedit sebelum disimpan. “ingatkan 10 menit …” menjadi pengingat. Bila gagal, alasannya tampil dan catatan bisa diketik |
| Tunda notifikasi saat mengetik | Pengaturan (bawaan aktif) | Hanya membaca waktu input terakhir (`GetLastInputInfo`). Tidak ada hook keyboard dan tidak ada isi ketikan yang dibaca/disimpan. Notifikasi dilepas setelah berhenti mengetik |
| Jam tenang otomatis | Pengaturan (jam mulai/selesai) | Redup 65% dan hanya peringatan kritis. Bawaan 22:00–07:00 |
| Musik fokus | Pengaturan (berkas/URL) | Playlist/URL pilihan pengguna diputar saat sesi fokus dimulai. App tidak membawa atau mengunduh musik |
| Visualizer musik | Pengaturan (bawaan aktif) | Batang bergerak di kartu media saat lagu diputar; dekoratif, bukan analisis audio |
| Warna sampul album | Pengaturan (mati bawaan) | Aksen mengikuti warna dominan sampul; kembali ke aksen pilihan bila tidak ada sampul |
| Bacakan notifikasi | Pengaturan | Notifikasi dibacakan dengan suara Windows; hanya saat dinyalakan, dan tidak membacakan isi yang sedang disembunyikan |
| Teks besar / kontras tinggi | Pengaturan | Teks 1,25x (jendela ikut membesar) dan aksen putih murni |

### Uji manual

```powershell
$env:ISLAND_NOTES = "$env:TEMP\catatan-uji.json"   # berkas catatan terpisah untuk uji
```

- **Ctrl+Alt+V**, ketik `catat beli susu` lalu Enter → catatan tersimpan dan muncul lagi saat query berikutnya.
- Menu klik kanan → **Catatan suara** → ucapkan `ingatkan 10 menit minum air` → pengingat muncul di kapsul setelah 10 menit (timer dicek tiap 30 detik).
- Nyalakan **Tunda notifikasi saat mengetik**, lalu ketik terus di aplikasi lain; notifikasi muncul setelah berhenti ±1,5 detik.
- Nyalakan **Jam tenang otomatis**: aktivitas non-kritis hilang dari kapsul, panggilan tetap tampil.

### Izin dan data Tahap 5b

- Mikrofon hanya dipakai saat jendela catatan suara terbuka; tidak ada rekaman yang disimpan.
- Pengenalan suara memakai mesin di perangkat. Bila paket bahasa tidak ada atau izin ditolak, penyebabnya ditampilkan.
- Tunda notifikasi hanya membaca selisih waktu input terakhir, bukan tombol atau teks.
- Catatan, pengingat, dan pengaturan hanya di perangkat; tidak ada sinkronisasi.

### Batasan Tahap 5b

- Visualizer dekoratif mengikuti irama tetap, bukan FFT audio.
- Jam tenang memakai granularitas satu jam, belum menit.
- Pengenalan suara bergantung pada paket bahasa dan izin mikrofon Windows.

## Tahap 5c: modul opsional

Semua modul punya saklar di **Pengaturan**. Yang butuh internet atau data
sensitif mati secara bawaan; tidak ada kegagalan yang didiamkan.

| Modul | Saklar | Perilaku |
|---|---|---|
| Status agen AI | Pengaturan (mati bawaan) | Membaca `%APPDATA%\DynamicIsland\agents\*.json` tiap 2 detik: satu berkas per sesi Claude Code, berisi alat, state, token terpakai, langkah terakhir (+/- baris), diff singkat, dan permintaan izin/pertanyaan. Chip sesi muncul bila ada lebih dari satu terminal dan memakai titik warna stabil per sesi; kartu bergaya Coucou menampilkan perintah dan tombol **Tolak/Izinkan/Selalu**, plus **Diff** untuk membaca diff penuh dan **Terminal** untuk membuka folder kerja sesi (pada permintaan yang menunggu, tombol ini mengembalikan keputusan ke prompt CLI). Saat sesi berakhir, kartu **selesai** dengan durasi tampil sekitar 8 detik. Kartu tetap terbuka sampai dijawab. Jawaban menulis `response-<id>.json` di folder `agents`. Berkas tunggal lama `agent-status.json` tetap dibaca sebagai fallback. Tanpa kunci API dan tanpa internet. Hook Claude Code bisa dipasang dari Pengaturan (lihat di bawah) |
| Terminal cepat | Pengaturan + `commands.json` | Hanya perintah yang didaftarkan pengguna; dijalankan dari palette setelah konfirmasi. Tidak ada eksekusi dari sumber luar |
| Tangkapan layar | Pengaturan (bawaan aktif) | Palette → **Tangkapan layar cepat** menyimpan PNG ke `Pictures\DynamicIsland`. Rekaman layar belum ada |
| Ticker RSS | Pengaturan + URL (mati bawaan) | Judul dan tautan saja, diperbarui tiap 15 menit; kegagalan jaringan tampil di kapsul |
| Asisten AI | Pengaturan (mati bawaan) | Jendela chat multi-turn dengan riwayat gelembung, pilihan penyedia: OpenAI, Claude, Gemini, DeepSeek, Qwen, Moonshot, Ollama, dan LM Studio. Endpoint/model bisa diubah; penyedia lokal boleh tanpa kunci. **Stop** membatalkan permintaan, **Obrolan baru** mengosongkan konteks, Enter mengirim dan Shift+Enter membuat baris baru. Riwayat bisa disimpan opt-in di `%APPDATA%\DynamicIsland\assistant-chat.json`; mematikan opsi menghapus berkasnya. Kunci API hanya di memori dan tidak disimpan; tidak ada yang dikirim sebelum **Kirim** |
| Plugin lokal | Pengaturan (mati bawaan) | Hanya `plugin.json` di `%APPDATA%\DynamicIsland\plugins` dengan izin `activity.show`/`ui.notify`. Plugin berjalan di proses ini; hanya pasang yang dipercaya |

### Integrasi Claude Code (hook relay)

Modul Status agen AI bisa menerima event langsung dari Claude Code tanpa menulis
berkas status manual. Buka **Pengaturan → Status agen AI**, nyalakan saklarnya,
lalu tekan **Pasang Hook Claude Code**. App menulis
`%APPDATA%\DynamicIsland\island-hook.ps1` + `island-hook.cmd`, menambahkan entri
hook ke `~/.claude/settings.json` (cadangan `.bak` bertanggal dibuat lebih dulu),
dan **Lepas Hook Claude Code** menghapus hanya entri milik `island-hook` tanpa
menyentuh hook lain.

Event yang diteruskan: `UserPromptSubmit` (mulai bekerja dan mengosongkan
langkah), `PreToolUse` (nama alat dan pertanyaan),`PostToolUse` (langkah +
  diff), `PermissionRequest` (kartu izin), dan `SessionEnd` (selesai + durasi). Setiap sesi
menulis berkasnya sendiri di `agents`, jadi beberapa terminal Claude Code bisa
berjalan bersamaan tanpa saling menimpa. Saat kartu izin atau pertanyaan muncul,
hook menunggu jawaban paling lama 25 detik; bila tidak ada jawaban, hook tidak
mengeluarkan keputusan dan prompt normal Claude Code tetap muncul. **Selalu**
hanya tampil bila Claude Code mengirim `permission_suggestions`, dan hook
menggemakan saran itu sebagai `updatedPermissions`.`AskUserQuestion` tampil sebagai pilihan tombol (termasuk multi-select) dan
dijawab lewat `updatedInput.questions` + `updatedInput.answers`. Tombol
**Terminal** pada kartu izin menulis `fallback` agar hook langsung keluar dan
prompt CLI asli muncul. **Uji Kartu Izin** menulis satu permintaan palsu agar
kartu bisa dicoba tanpa menjalankan Claude Code.

### Uji manual Tahap 5c

```powershell
# Status agen: tulis satu berkas sesi, lalu nyalakan saklar Status agen AI
New-Item -ItemType Directory -Force "$env:APPDATA\DynamicIsland\agents" | Out-Null
$agent = "$env:APPDATA\DynamicIsland\agents\uji.json"
'{"tool":"Claude Code","session_id":"uji","cwd":"C:\\Proyek","state":"waiting","used":120000,"limit":200000,"steps":[{"tool":"Edit","summary":"Edit: Program.cs","added":4,"removed":1}],"request":{"id":"uji-1","summary":"Izinkan ubah berkas","detail":"Edit Program.cs","can_always":true}}' | Set-Content $agent

# Terminal: daftarkan satu perintah, lalu cari namanya di Ctrl+Alt+V
'[{"Name":"Build","FileName":"dotnet","Arguments":"build","Confirm":true}]' | Set-Content "$env:APPDATA\DynamicIsland\commands.json"
```

- **Pengaturan → Status agen AI → Uji Kartu Izin** → kartu izin muncul di kapsul; **Izinkan** menulis respons berisi `"approved": true`, **Selalu** menambahkan `"always": true`, dan kartu hilang. Dengan beberapa berkas sesi, chip nama proyek muncul; klik chip untuk berpindah kartu. **Diff** membuka jendela baca-saja berisi hunk terakhir (Esc menutup), dan **Terminal** membuka `wt.exe` (fallback `cmd.exe`) di `cwd` sesi.
- **Ctrl+Alt+V** → `Build` → konfirmasi Ya → `dotnet build` berjalan tanpa shell.
- **Ctrl+Alt+V** → `Tangkapan layar cepat` → PNG muncul di Pictures dan kapsul memberi umpan balik.
- Nyalakan **Ticker RSS**, isi URL feed, tunggu ≤ 15 menit (atau mulai ulang app) → judul berputar tiap 8 detik.
- Nyalakan **Asisten AI**, buka palette → **Asisten AI**, pilih penyedia (misalnya OpenAI atau Ollama), isi kunci bila perlu, lalu kirim pertanyaan. Memilih penyedia mengisi endpoint dan model bawaannya; keduanya tetap bisa diedit. Kirim pertanyaan lanjutan untuk menguji konteks; **Stop** membatalkan permintaan dan **Obrolan baru** memulai konteks kosong. Nyalakan **Simpan riwayat obrolan** untuk memuat percakapan saat jendela dibuka lagi.

### Izin dan data Tahap 5c

- Status agen dan terminal hanya membaca berkas lokal yang Anda tulis sendiri; tidak ada jaringan.
- Ticker mengirim satu GET HTTPS ke URL feed pilihan Anda tiap 15 menit. Mati bawaan.
- Asisten mengirim pertanyaan dan kunci hanya ke endpoint/penyedia yang Anda pilih, hanya saat **Kirim**. OpenAI-compatible memakai header Bearer; Claude memakai `x-api-key` + `anthropic-version`; Gemini memakai `?key=`. Kunci tidak disimpan.
- Tangkapan layar menulis PNG ke Pictures; tidak diunggah.
- Plugin hanya dimuat dari folder pengguna dan hanya izin yang dikenal; plugin berjalan in-process, jadi tidak ada sandbox penuh.

### Batasan Tahap 5c

- Rekaman layar belum diimplementasikan; hanya tangkapan layar.
- Relay hook hanya untuk Claude Code; alat agen lain harus menulis `agents\*.json` sendiri (atau `agent-status.json` lama). Hook butuh PowerShell dan baru aktif saat sesi Claude Code berikutnya.
- `AskUserQuestion` mendukung satu sampai empat pertanyaan, pilihan tunggal, dan multi-select lewat tombol. Untuk jawaban teks bebas, tekan **Terminal**: hook langsung keluar tanpa keputusan dan prompt CLI asli muncul (tidak perlu menunggu 25 detik).
- Ticker hanya RSS/Atom, bukan kurs atau harga khusus.
- Plugin berjalan dengan kepercayaan penuh setelah manifest lolos; toko tema/komunitas tetap ditunda.


## Fitur

| Fitur | Cara menyalakan | Yang tampil |
|---|---|---|
| Mode ringkas | Klik kanan → **Mode tampilan → Ringkas** | Ukuran lebih kecil di semua state: expanded 400 x 128, compact 168 x 30 (timer 220 x 32, rapat 252 x 32), notifikasi 272 x 72, minimal 30 x 30 |
| Kalender berikutnya | Berkas `.ics` lokal (lihat di bawah) | Judul acara, hitung mundur (`mulai dalam 15 menit`), tombol **Gabung** bila acara punya tautan |
| Progres live | Event palsu `download`/`order` | Persen dan garis progres di kapsul, garis penuh di kartu expanded |
| Baterai | Otomatis, tanpa izin | Alert 4 detik saat baterai melewati batas 15% atau saat charger dicolok |
| Perangkat terpasang | Otomatis, tanpa izin | Alert 4 detik saat daftar volume yang bisa dilepas berubah |
| File shelf | Klik kanan → **Shelf berkas** | Area putus-putus 312 x 84 tempat menaruh berkas (maks. 12); klik nama berkas untuk membukanya |
| Dua kapsul (Tahap 3) | Klik kanan → **Dua kapsul** | Aktivitas kedua tampil sebagai kapsul minimal 34 x 34 di kanan kapsul utama (jarak 8 px); klik kapsul kecil itu untuk menjadikannya utama |
| Penempatan otomatis (Tahap 3) | Otomatis; saklar **Penempatan otomatis** di menu klik kanan | Saat game layar penuh atau peramban maximized di depan, kapsul pindah ke kiri tengah dengan jarak 8 px supaya tidak menutupi tab, bilah alamat, atau HUD; kembali ke tengah atas saat window itu tidak lagi menutup layar |
| Timer asli (Tahap 3) | Klik kanan → **Timer** → **Fokus 25 menit** / **Stopwatch** | Hitung mundur berjalan sungguhan di kapsul, tombol **Jeda**/**Lanjut** dan **Ulangi** di kartu expanded, lalu alert **Timer selesai** 4 detik |
| Now Playing sungguhan (Tahap 3) | Otomatis; tanpa izin | Judul, artis, dan progres dari pemutar yang sedang aktif |
| Kontrol media di kartu (baru) | Klik kapsul saat lagu/video tampil | Kartu media 480 x 152: judul + artis, **baris lirik** (bila ada), garis timeline dengan waktu berjalan/total, dan tiga tombol ikon bundar 40 x 32 — sebelumnya, putar/jeda, berikutnya. Tombol memakai glyph Segoe MDL2 Assets dan label bahasa yang aktif |
| Lirik lokal (baru) | Taruh `Artis - Judul.lrc` di `%APPDATA%\DynamicIsland\lyrics` (atau folder `ISLAND_LYRICS`) | Baris lirik yang cocok dengan posisi lagu tampil di bawah judul dan berganti sendiri. Tanpa berkas .lrc, baris itu tidak ditampilkan dan tidak ada unduhan apa pun |
| Aksi cepat (Tahap 3) | Tekan-tahan kapsul 500 ms, atau menu **Aksi cepat** | Panel 312 x 64 berisi tombol cepat yang dapat diatur pengguna di `%APPDATA%\DynamicIsland\quick-actions.json` (media, timer, tangkapan layar, kamera, catatan, clipboard) |
| Gestur gulir (Tahap 3) | Gulir saat kursor di atas kapsul | Gulir ke atas = lagu sebelumnya, ke bawah = lagu berikutnya |
| Pengaturan tersimpan (Tahap 3) | Otomatis | Mode tampilan, dua kapsul, penempatan otomatis, bahasa, Mode Kocak, aksen, posisi, prioritas, dan saklar notifikasi disimpan di `%APPDATA%\DynamicIsland\settings.json` dan dipakai lagi saat app dibuka |
| Bahasa (Tahap 3) | Klik kanan → **Bahasa → Indonesia/English** | Seluruh menu, label tombol, rak berkas, dan teks pembaca layar berganti bahasa; teks alert (baterai, timer, kalender) ikut berganti pada kejadian berikutnya |
| Mode Kocak (Tahap 3) | Klik kanan → **Mode Kocak** | Nama menu dan teks alert memakai varian kocak (`menu.quit` → "Pamit", baterai lemah → "20%. Colokin, kasihan dia."). Pembaca layar tetap membaca versi serius |
| Aksen warna (Tahap 3) | Klik kanan → **Aksen warna** | Oranye (bawaan), Biru, Ungu, atau Hijau; berlaku langsung ke titik idle, glyph, garis progres, dan fokus tombol |
| Posisi (Tahap 3) | Klik kanan → **Posisi** | Tengah atas (bawaan), kiri atas, atau kanan atas, 8 px dari tepi. Penempatan adaptif tetap memindahkan kapsul ke kiri tengah saat game layar penuh atau peramban maximized |
| Prioritas (Tahap 3) | Klik kanan → **Prioritas** | **Bawaan**, **Musik utama**, atau **Timer utama**: jenis yang dipilih naik ke prioritas 95 sehingga jadi aktivitas utama, tanpa mengubah prioritas jenis lain |
| Rapat & mikrofon (Tahap 1) | Otomatis; tanpa izin | Selama aplikasi lain memakai mikrofon, kapsul menampilkan nama aplikasi dan durasi (`Teams · Mikrofon aktif · 05:12`). Tombol **Bisukan/Nyalakan** mengubah mikrofon bawaan lewat Core Audio, **Kembali** membawa jendela aplikasi itu ke depan |
| Notifikasi Windows (Tahap 1) | Klik kanan → **Notifikasi Windows** (izin diminta saat itu) | Notifikasi toast terbaru tampil 4 detik dengan judul, isi, dan tombol **Tandai dibaca**. Bila izin ditolak atau API tidak tersedia, alasannya muncul di kapsul |
| Onboarding (baru) | Otomatis saat app pertama kali jalan (belum ada `settings.json`) | Jendela pengaturan awal: bahasa, posisi, aksen, Mode Kocak, dan mulai otomatis. Semua perubahan langsung terlihat di kapsul; menutup jendela menyimpan berkas pengaturan supaya onboarding tidak muncul lagi |
| Pengaturan (baru) | Klik kanan → **Pengaturan…** | Jendela yang sama untuk diubah kapan saja, tanpa perlu mengingat menu klik kanan |
| Mulai otomatis saat login (baru) | Jendela pengaturan → **Mulai otomatis saat login** | Satu nilai `DynamicIsland` di `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Bila registry menolak, kotak centang kembali mati dan alasannya tampil di bawahnya |

### Kalender `.ics`

Path dibaca dari variabel lingkungan `ISLAND_ICS`; tanpa itu app memakai
`%TEMP%\dynamic-island.ics`. Berkas dibaca ulang setiap 30 detik. Format yang
didukung: `SUMMARY`, `DTSTART`, `DTEND`, `DESCRIPTION`, `LOCATION`, `UID`
(waktu UTC `...Z`, waktu lokal, dan tanggal saja), termasuk baris terlipat.

Tautan pertemuan diambil dari `DESCRIPTION` lalu `LOCATION`; tombol **Gabung**
membuka tautan itu di browser. Berkas dibaca lokal, tanpa jaringan.

### Lirik `.lrc`

Lirik tidak diunduh: app hanya membaca berkas yang kamu taruh sendiri di
`%APPDATA%\DynamicIsland\lyrics` (bisa dialihkan dengan `ISLAND_LYRICS`). Nama
berkas yang dicoba: `Artis - Judul.lrc`, lalu `Judul.lrc`, tanpa membedakan
huruf besar-kecil. Format LRC yang dibaca: `[mm:ss]`, `[mm:ss.xx]`,
`[mm:ss.xxx]`, beberapa tag pada satu baris; tag metadata seperti `[ar:...]`
dilewati. Berkas dibaca sekali per lagu, bukan tiap detik.

## Menguji manual

```
cd windows
powershell -File Scripts/fake-events.ps1 all      # media, timer, notifikasi, rapat, unduhan
powershell -File Scripts/fake-events.ps1 call     # hanya rapat
powershell -File Scripts/fake-events.ps1 notify   # notifikasi hilang setelah 4 detik
powershell -File Scripts/fake-events.ps1 ics      # kalender uji: acara mulai 15 menit lagi
powershell -File Scripts/fake-events.ps1 ics-clear
powershell -File Scripts/fake-events.ps1 raw '{"op":"clearAll"}'
```

Klik kapsul untuk membuka (compact → expanded). Klik lagi, tekan Esc, atau tunggu
4 detik untuk ciut kembali. Enter/Spasi juga membuka dan menutup.

Skenario uji:

1. Jalankan `fake-events.ps1 ics`, tunggu ≤ 30 detik → kapsul menampilkan
   **Rapat Produk**, `mulai dalam 15 menit`, dan tombol **Gabung**. Jalankan
   `ics-clear` → kapsul kalender hilang pada pembacaan berikutnya.
2. Klik kanan → **Mode tampilan → Ringkas** → kapsul mengecil di semua state;
   ganti kembali ke **Standar** untuk ukuran spec.
3. Cabut/colok charger → alert **Mengisi daya** muncul 4 detik.
4. Colok lalu cabut USB flashdisk → alert **N perangkat terhubung** muncul dan
   hilang sendiri.
5. Klik kanan → **Shelf berkas**, tarik 1–2 berkas ke kapsul → nama berkas
   tampil; klik nama berkas untuk membukanya; **Kosongkan shelf** menghapus isi.
6. Kirim `fake-events.ps1 order` → kartu pesanan dengan progres 60%.
7. Klik kanan → **Dua kapsul**, lalu kirim `timer` saat media tampil → muncul
   kapsul minimal kedua di kanan. Klik kapsul kecil itu → media pindah jadi
   utama dan timer turun ke kapsul kedua. Matikan lagi → kapsul kedua hilang.
8. Buka game layar penuh (atau Chrome/Edge/Firefox yang di-maximize) → kapsul
   bergeser ke kiri tengah dalam ≤ 1 detik. Alt+Tab ke desktop → kapsul kembali
   ke tengah atas. Matikan **Penempatan otomatis** untuk mengunci posisi.
9. Klik kanan → **Timer → Fokus 25 menit** → kapsul menampilkan `25:00` dan
   berjalan mundur tiap detik; klik untuk membuka → tombol **Jeda** dan
   **Ulangi**. Biarkan sampai nol → alert **Timer selesai** muncul 4 detik.
   **Stopwatch** menghitung naik tanpa garis progres.
10. Putar lagu di Spotify/browser/player apa pun → kapsul menampilkan judul dan
    artis; tombol **Jeda/Berikutnya** di kartu expanded mengendalikan pemutar
    itu. Tanpa sesi aktif, kapsul media tidak muncul.
11. Tekan-tahan kapsul 500 ms → panel aksi cepat 312 x 64; klik di luar atau
    Esc menutupnya. Menu **Aksi cepat** memberi jalan yang sama untuk keyboard.
12. Gulir di atas kapsul → lagu berikutnya/sebelumnya, sama seperti tombol di
    kartu expanded.
13. Ubah mode tampilan atau dua kapsul, tutup app, buka lagi → pilihan tadi
    masih terpakai (berkas pengaturan di `%APPDATA%\DynamicIsland`).
14. Klik kanan → **Bahasa → English** → semua menu jadi bahasa Inggris; ganti
    balik ke **Indonesia**.
15. Klik kanan → **Mode Kocak** (mati) → menu kembali serius; nyalakan lagi →
    teks kocak muncul lagi. Kirim `fake-events.ps1 notify` pada kedua mode untuk
    melihat varian serius dan kocak pada teks alert.
16. Klik kanan → **Aksen warna → Ungu** → titik idle, glyph, dan garis progres
    ikut ungu tanpa restart; pilih **Oranye** untuk kembali ke spesifikasi.
17. Klik kanan → **Posisi → Kanan atas** → kapsul pindah ke pojok kanan atas;
    lalu **Prioritas → Musik utama** dan kirim `fake-events.ps1 all` → kapsul
    media menjadi utama meski timer punya prioritas lebih tinggi.
18. Buka aplikasi yang memakai mikrofon (Teams, Zoom, Voice Recorder) dan
    bicara sebentar → dalam ≤ 5 detik kapsul menampilkan `Teams · Mikrofon
    aktif · 00:12` berjalan naik. Klik tombol **Bisukan** → subjudul berganti
    `Mikrofon dibisukan`, dan indikator mic di aplikasi rapat ikut mati. Klik
    **Nyalakan** untuk mengembalikannya. **Kembali** membuka jendela aplikasi
    rapat bila nama prosesnya sama dengan nama aplikasi.
19. Klik kanan → **Notifikasi Windows** → Windows bertanya izin. Setelah
    diizinkan, kirim notifikasi apa pun → kapsul menampilkannya 4 detik; klik
    **Tandai dibaca** untuk membuangnya dari pusat notifikasi. Bila izin
    ditolak, kapsul menampilkan alasannya, bukan diam saja.
20. Untuk uji tanpa membuka aplikasi rapat: `ISLAND_NOTIFICATIONS=1` menyalakan
    pemantau notifikasi seperti mencentang menunya (hasil izin dicatat di log).
21. Hapus/pindahkan sementara `%APPDATA%\DynamicIsland\settings.json`, jalankan
    app → jendela **Halo! Ini Dynamic Island** muncul di tengah layar. Tutup →
    berkas pengaturan dibuat, dan app berikutnya tidak onboarding lagi. Untuk uji
    dengan berkas terpisah tanpa menyentuh pengaturan asli, set
    `ISLAND_SETTINGS=%TEMP%\island-uji.json`.
22. Jendela pengaturan → centang **Mulai otomatis saat login** → nilai
    `DynamicIsland` muncul di `HKCU\...\Run` dan menunjuk exe yang sedang jalan;
    hilangkan centang → nilainya hilang.
23. Uji autostart tanpa klik UI: jalankan app dengan `ISLAND_AUTOSTART_CHECK=1`,
    lalu lihat log — status dibaca, ditulis, dibaca ulang, dan dipulihkan.
24. DPI/multi-monitor: setiap kali mulai, log mencatat satu baris per monitor
    (resolusi, area kerja, DPI efektif, primer) dan ukuran kapsul dalam DIP pada
    skala jendela itu (mis. `dpi 120x120 (125%)` dan `kapsul: 34x34 DIP`).
25. Putar lagu, klik kapsul → kartu media 480 x 152 berisi judul, artis, garis
    timeline dengan `0:42` / `3:21`, serta tombol **sebelumnya**, **putar/jeda**,
    dan **berikutnya** yang mengendalikan pemutar. Klik lagi atau Esc menutup.
26. Taruh `Artis - Judul.lrc` di `%APPDATA%\DynamicIsland\lyrics`, putar lagu
    yang namanya cocok → baris lirik muncul di bawah judul dan berganti mengikuti
    posisi lagu. Log mencatat `lirik: <berkas> (<n> baris)` saat berkas terbaca.
27. Klik kanan → **Shelf berkas** saat kartu media terbuka → isi kartu
    disembunyikan dan hanya area shelf yang tampil; tutup shelf untuk kembali.

Semua pesan (termasuk aksi yang ditekan) dicatat di `%TEMP%\dynamic-island.log`.

## Izin yang dibutuhkan

Tidak ada izin admin, aksesibilitas, atau rekaman layar. Jaringan hanya dipakai
ticker dan asisten AI, keduanya mati bawaan dan hanya ke URL yang Anda isi.
Named pipe
hanya lokal di mesin yang sama. Tiga hal yang menyentuh sistem:

- **Status mikrofon**: app hanya membaca registry privasi Windows
  (`CapabilityAccessManager\ConsentStore\microphone`) untuk tahu aplikasi mana
yang sedang memakai mikrofon, namanya, dan kapan mulai. Isi suara tidak pernah
dibaca, tidak direkam, dan tidak disimpan.
- **Bisukan mikrofon**: tombol Bisukan/Nyalakan mengubah status mute mikrofon
  bawaan lewat Core Audio, hanya selama tombol itu ditekan. Tidak ada perekaman.
- **Notifikasi Windows**: memakai `UserNotificationListener` yang butuh izin
  eksplisit. Izin hanya diminta saat fitur dinyalakan dari menu, dan isi
  notifikasi hanya dibaca di memori (tidak ditulis ke cakram, tidak dikirim ke
  mana pun). Bila izin ditolak, app menampilkan sebabnya.
- **Mulai otomatis**: satu nilai di `HKCU\...\Run` yang menunjuk exe app, hanya
  ditulis saat kamu mencentangnya (tidak oleh installer). Mencabutnya menghapus
  nilai yang sama; `uninstall.ps1` juga membersihkannya.

Window dibuat transparan,
selalu di atas, tanpa fokus saat muncul (`ShowActivated="False"`). Tahap 2 hanya
membaca path `.ics` (dari `ISLAND_ICS` atau `%TEMP%`), status daya lewat
`GetSystemPowerStatus`, daftar drive, dan berkas yang sengaja ditarik ke shelf.
Shelf menyimpan path di memori saja, tidak menyalin atau mengunggah berkas.
Untuk penempatan adaptif, app hanya membaca nama proses dan kotak window yang
sedang fokus lewat `GetForegroundWindow`/`GetWindowRect` (tanpa hook keyboard
atau mouse, tanpa hak admin), sekali per detik. Now Playing dibaca lewat API
Windows `SystemMediaTransportControls` untuk pemutar yang sedang aktif; app
tidak merekam audio. Berkas yang ditulis app hanya di `%APPDATA%\DynamicIsland`
(pengaturan, `agents\response-*.json`, `commands.json`, `notes.json`, skrip hook, dan `assistant-chat.json` bila riwayat chat diaktifkan)
dan, bila hook dipasang, satu entri `island-hook` di `~/.claude/settings.json`
beserta cadangan `.bak`-nya.

## Isi folder

- `DynamicIsland.Core` — model, antrean prioritas, state machine, parser event,
  metrik, mode tampilan, aturan baterai/perangkat, rencana kalender, pembaca
  `.ics`, mesin timer, aturan penempatan, kustomisasi (aksen/posisi/prioritas),
  parser lirik LRC (`Lyrics.cs`), katalog string (`strings-indonesia.json`,
  `strings-english.json`), dan penyimpanan pengaturan. Bebas UI.
- `DynamicIsland.Core.Tests` — tes antrean, transisi state, parser, controller,
  metrik, mode tampilan, baterai/perangkat, kalender, `.ics`, timer, penempatan,
  pengaturan, katalog string (kedua bahasa), dan kustomisasi.
- `DynamicIsland.App` — window WPF, tampilan kapsul, animasi pegas, named pipe,
  demo, monitor baterai/drive/kalender/media/timer, pemantau window depan,
  shelf berkas, panel aksi cepat, tema aksen (`Theme.cs`), monitor rapat
  (`MicrophoneMonitor`), mute mikrofon (`MicrophoneMute`), pemantau notifikasi
  (`NotificationMonitor`), jendela onboarding/pengaturan (`SettingsWindow`),
  autostart (`StartupRegistration`), log monitor/DPI (`DisplayInfo`), dan pembaca
  lirik lokal (`LyricsLibrary`).
- `Scripts/fake-events.ps1` — kirim event dan tulis kalender uji.
- `Scripts/install.ps1`, `Scripts/uninstall.ps1` — pasang dan cabut untuk pengguna
  saat ini, tanpa admin.

## Teks, bahasa, dan kepribadian

Semua teks UI dan alert berasal dari `DynamicIsland.Core/strings-*.json`; kode
tidak menulis teks kocak langsung di tampilan. Tiap kunci punya varian `serius`
dan `kocak`; bila varian kocak tidak ada, versi serius yang dipakai. Kunci yang
benar-benar tidak ditemukan ditampilkan apa adanya supaya tidak hilang diam-diam.

Aturan yang dipegang: teks penting (baterai lemah, kegagalan, izin) tetap serius
dan humor hanya tambahan; pembaca layar selalu membaca versi serius; satu tombol
**Mode Kocak** di menu klik kanan selalu bisa mematikannya. Mode Kocak menyala
secara bawaan sesuai `CLAUDE.windows.md`.

## Batasan

- Notifikasi hanya bisa ditandai dibaca, belum bisa dibalas langsung dari
  kapsul (balas cepat butuh UI input teks dan dukungan tombol balasan dari app
  pengirim). Izin `UserNotificationListener` bisa ditolak pengguna atau tidak
  didukung di sebagian mesin; app menampilkan alasannya.
- Rapat dikenali dari pemakaian mikrofon, bukan dari aplikasi rapat tertentu:
  perekam suara biasa juga dianggap rapat. **Kembali** hanya bekerja bila nama
  proses aplikasi sama dengan nama yang tercatat di registry; kalau tidak, app
  hanya mencatat kegagalan di log.
- **Bisukan** mengubah mikrofon bawaan seluruh sistem (bukan hanya satu app),
  jadi mikrofon mati untuk semua aplikasi selama tombol itu aktif. Tombol
  aksi lain hanya dicatat ke log, kecuali **Gabung** pada acara kalender dan
  aksi media/timer.
- Media memakai sesi Now Playing Windows: pemutar yang tidak mendaftar ke
  SystemMediaTransportControls (mis. app lama) tidak terlihat.
- Timer asli berjalan di dalam app (bukan timer sistem), jadi ikut berhenti
  bila app ditutup, dan hanya satu timer yang aktif pada satu waktu.
- Aksi cepat dapat dikustomisasi daftarnya lewat `quick-actions.json`.
- Installer Inno Setup tersedia lewat `windows/installer.iss` (atau `install.ps1` tanpa admin).
- Progress media dihitung dari posisi yang dilaporkan pemutar, jadi bisa
  meleset sedikit pada pemutar yang jarang memperbarui posisi.
- Lirik hanya dari berkas `.lrc` lokal yang namanya cocok dengan artis/judul;
  Windows tidak menyediakan API lirik, jadi tidak ada lirik otomatis. Video di
  YouTube juga jarang punya judul yang cocok dengan nama berkas.
- Kontrol media mengikuti kemampuan pemutar: Sebelumnya/Berikutnya bisa ditolak
  pemutar tertentu (mis. video tunggal), dan penolakan itu dicatat di log.
- Ukuran kartu expanded sekarang 480 x 152 (ringkas 400 x 128), lebih kecil dari
  wireframe awal 560 x 176 supaya tidak menutupi konten; `shared/SPEC.md` sudah
  disesuaikan. Tim tidak mengecilkan kartu notifikasi (tetap 312 x 84).
- Kalender hanya membaca berkas `.ics` lokal; kalender Windows/Outlook belum
  dibaca, dan tidak ada pengingat atau acara berulang yang dihitung sendiri.
- "Perangkat terhubung" di laptop berarti volume yang bisa dilepas (USB, kartu
  SD). Bluetooth butuh WinRT dan izin app model, jadi belum dipakai.
- Progres live baru dari event palsu: belum ada pemantau unduhan sistem.
- Shelf menyimpan path di memori (maks. 12), tidak bertahan setelah app ditutup.
- Tahap 3 baru sebagian: kapsul kedua sudah bisa diketuk untuk dipromosikan dan
  penempatan adaptif sudah jalan, tetapi belum ada sinkronisasi dengan HP.
- Penempatan adaptif hanya mengenali peramban dari nama proses (Chrome, Edge,
  Firefox, Brave, Opera, Vivaldi, Chromium, Arc); peramban lain diperlakukan
  sebagai aplikasi biasa. Game dikenali dari window layar penuh, bukan dari
  daftar judul, jadi presentasi layar penuh juga ikut dianggap game.
- Posisi kiri tengah diperhitungkan dari work area layar utama; monitor kedua
  belum dipakai.
- Gestur geser (drag) belum ada; laptop memakai gulir untuk pindah lagu.
- Kustomisasi baru mencakup aksen, posisi, prioritas, bahasa, dan Mode Kocak;
  ukuran kapsul per state belum bisa diatur sendiri.
- Widget layar kunci tidak mungkin untuk app Win32 biasa (dibatasi oleh Windows),
  dan sinkronisasi dengan HP belum ada.
- Pemasangan memakai skrip PowerShell, bukan MSIX/installer bertanda tangan:
  mesin ini tidak punya Windows SDK (`makeappx`) maupun sertifikat, jadi paket
  MSIX belum bisa dibuat dan diuji di sini.
- Uji DPI hanya bisa dijalankan pada konfigurasi mesin ini (satu monitor 1920x1080
  pada 125%); jalur dua monitor dan tiga skala belum diukur di mesin lain.

## Lisensi

MIT (lihat `LICENSE` di akar repo). Tidak ada iklan dan tidak ada kode dari
proyek GPL v3. Aturan kontribusi ada di `CONTRIBUTING.md`, kebijakan privasi di
`docs/PRIVACY.md`, dan arsitektur di `docs/ARCHITECTURE.md`.
