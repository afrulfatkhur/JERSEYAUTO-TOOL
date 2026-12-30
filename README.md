# JERSEY AUTO TOOL

Satu aplikasi desktop Windows untuk produksi jersey: order Excel atau manual, Nopung Generator, Auto PowerClip, dan Auto Layout (nesting + rotasi), terhubung ke CorelDRAW.

![Auto Layout](docs/images/auto-layout.png)

## Status verifikasi

| Bagian | Status |
|---|---|
| Build Release dan test otomatis | Lulus |
| UI dan alur lengkap dengan mode simulasi | Dijalankan |
| Operasi COM di CorelDRAW asli (2024/2025/2026) | **Belum diverifikasi.** Jalankan **CorelDRAW → JALANKAN UJI** di komputer produksi, lalu ikuti [daftar periksa](docs/VERIFIKASI_CORELDRAW.md) |

Test otomatis memakai CorelDRAW tiruan. Itu bukan bukti PowerClip bekerja di CorelDRAW asli.

## Menjalankan

Prasyarat: Windows 10/11 64-bit, CorelDRAW 2024 atau lebih baru. Microsoft Excel tidak diperlukan.

**Dari Visual Studio Community 2026** (workload *.NET desktop development*, .NET 10 SDK):

1. `git clone https://github.com/afrulfatkhur/JERSEYAUTO-TOOL.git`
2. Buka `JerseyAutoTool.sln`
3. Jadikan `JerseyAutoTool.App` sebagai *Startup Project*, lalu tekan F5

**Dari terminal:**

```
dotnet build JerseyAutoTool.sln -c Release
dotnet test JerseyAutoTool.sln -c Release
dotnet publish src/JerseyAutoTool.App -c Release -r win-x64 --self-contained -o publish
```

Hasil `publish/JerseyAutoTool.exe` bisa disalin sefolder ke komputer lain tanpa memasang .NET. Build Windows yang sama dibuat otomatis di tab **Actions** (artifact `JerseyAutoTool-win-x64`).

## Alur kerja

1. **CorelDRAW**: buka CorelDRAW dan dokumen, klik HUBUNGKAN. Pertama kali, klik JALANKAN UJI.
2. **Excel / Orders**: impor XLSX/CSV atau pilih TANPA EXCEL. Contoh: `samples/contoh-order.xlsx`.
3. **Template Manager**: pilih semua potongan pola di CorelDRAW, klik SET TEMPLATE. Setiap potongan memuat teks ukuran; label `NAMAD`, `NAMAB`, `00D`, `00B` akan diganti nama dan nomor.
4. **Auto PowerClip** (bila perlu): deteksi, periksa, pratinjau, terapkan. Hasilnya bisa langsung dijadikan template jersey.
5. **Auto Layout**: generate jersey, hitung layout, periksa pratinjau, terapkan.

**Nopung Generator** punya enam mode dan bisa memakai Group template CorelDRAW (teks `NAMA` dan `00`, boleh dobel untuk bayangan).

Tanpa CorelDRAW, alur bisa dicoba lewat **CorelDRAW → Mode simulasi**.

## Pengaman

- Artwork, pola, dan template asli tidak diubah; aplikasi bekerja pada salinan.
- Aplikasi hanya bisa menghapus objek bernama `JAT|…`, yaitu buatannya sendiri.
- Setiap operasi menjadi satu langkah Undo di CorelDRAW, dan PowerClip serta layout punya tombol rollback.
- Hasil PowerClip dan posisi layout dibaca ulang; sukses hanya dilaporkan bila cocok.
- Pola yang meragukan dilaporkan, tidak ditebak. Lengan tidak pernah dicerminkan tanpa centang pengguna.

## Ukuran

S Anak, M Anak, L Anak, XL Anak, S, M, L, XL, 2XL, 3XL, 4XL, 5XL, 6XL, 7XL, 8XL. `XXL` dibaca 2XL. Tulisan di luar katalog, misalnya `XXL Anak`, ditandai salah sampai Anda membuat alias di Size Manager.

## Struktur

| Proyek | Isi |
|---|---|
| `JerseyAutoTool.Core` | Model data, katalog ukuran, geometri, kontrak CorelDRAW |
| `JerseyAutoTool.Nesting` | Mesin nesting No-Fit Polygon (Clipper2) |
| `JerseyAutoTool.Application` | Order, generator, deteksi pola, PowerClip, template, layout |
| `JerseyAutoTool.Infrastructure` | SQLite, Excel/CSV (ClosedXML), log (Serilog) |
| `JerseyAutoTool.CorelDraw` | Adapter COM dan simulator |
| `JerseyAutoTool.App` | Windows Forms |
| `tests/JerseyAutoTool.Tests` | xUnit |

Data lokal: `%LOCALAPPDATA%\JerseyAutoTool`. Detail teknis: [docs/ARSITEKTUR.md](docs/ARSITEKTUR.md). Spesifikasi awal: [docs/MASTER_IMPLEMENTATION_PROMPT.md](docs/MASTER_IMPLEMENTATION_PROMPT.md).
