# Arsitektur

## Nesting

Untuk setiap objek dan setiap sudut yang diizinkan, mesin menghitung daerah posisi yang sah:

    (area mesin − margin) − gabungan No-Fit Polygon semua objek terpasang

Titik sudut daerah itu menjadi kandidat posisi, sehingga celah antar objek dan lekukan pola ikut dicoba. Beberapa urutan dan strategi dibandingkan; yang dipilih adalah yang paling sedikit objek tak muat, lalu paling sedikit lembar, lalu tinggi terpakai terkecil. Jumlah percobaan ditentukan oleh ukuran masalah, bukan waktu, jadi hasilnya deterministik.

- Kontur disederhanakan hanya ke arah luar. `LayoutValidator` memeriksa ulang memakai kontur asli dengan toleransi 0,03 mm.
- Lubang di dalam objek dianggap terisi, dan celah antar huruf hingga sekitar 6 mm dianggap tertutup. Rangkaian huruf yang sangat rumit disederhanakan lebih jauh.
- Pembanding di server 2 inti: 400 potong pola (100 jersey, 11 ukuran) sekitar 5 detik; 300 nama unik sekitar 20 detik.

## CorelDRAW

- `ICorelDraw` adalah satu-satunya batas ke CorelDRAW. `CorelDrawCom` memakai late binding (ProgID 25, 26, 27), `SimulatedCorelDraw` untuk test dan latihan.
- Semua panggilan berjalan di satu thread STA (`CorelSession`). Panggilan yang ditolak saat CorelDRAW sibuk dicoba ulang hingga 30 detik.
- `Document.Unit` diset ke milimeter selama terhubung dan dikembalikan saat diputus.
- Objek dilacak dengan `StaticID`. Seleksi yang memuat Id ganda ditolak dengan petunjuk perbaikan.

### Sumber API yang dipakai

| API | Dasar |
|---|---|
| `ActiveSelectionRange`, `Duplicate`, `SetSize`, `LeftX/BottomY`, `Text.Story.Text`, `CreateShapeRange`, `Group`, `Optimization`, tipe objek 3/6/7 | Sudah dipakai di aplikasi Corel terdahulu |
| `AddToPowerClip`, `PowerClip.ExtractShapes`, `RotateEx`, `Flip`, `StaticID`, `Shapes.FindShape`, `DisplayCurve`, `CreateRectangle2`, `CreateArtisticText`, `StartingControlPointX`, `BeginCommandGroup` | Dokumentasi object model Corel |
| `CopyToLayer`, `UngroupEx`, `CharSpacing`, `SubPath.StartNode`, `Segment.EndNode`, `Document.Dirty` | Belum dicocokkan dengan dokumentasi maupun type library; perlu dipastikan di komputer dengan CorelDRAW |

## Batasan yang diketahui

- Hanya halaman aktif yang diproses.
- Kontur bitmap memakai kotaknya.
- Order, profil, template, preset, dan riwayat disimpan otomatis di SQLite.
- Potongan hasil generate yang diputar manual tepat 180° di tempat tidak terdeteksi; hitung layout setelah generate ulang bila melakukannya.
- Template menunjuk objek di dokumen CorelDRAW, jadi dokumennya harus terbuka saat generate.
- Format `.xls` lama harus disimpan ulang sebagai `.xlsx`.
