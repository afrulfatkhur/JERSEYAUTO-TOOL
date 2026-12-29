using JerseyAutoTool.Core;

namespace JerseyAutoTool.Application;

public sealed record SelfTestStep(string Name, bool Passed, string Detail);

/// <summary>
/// Uji setiap operasi COM yang dipakai aplikasi pada dokumen sementara di CorelDRAW yang terpasang.
/// Inilah bukti bahwa PowerClip dkk. benar-benar bekerja di komputer tersebut, bukan test tiruan.
/// </summary>
public static class CorelSelfTest
{
    public static List<SelfTestStep> Run(ICorelDraw c)
    {
        var steps = new List<SelfTestStep>();
        void Step(string name, Func<string> test)
        {
            try { steps.Add(new(name, true, test())); }
            catch (Exception ex) { steps.Add(new(name, false, ex.Message)); Serilog.Log.Error(ex, "Uji CorelDRAW gagal: {Step}", name); }
        }
        static void Check(bool ok, string message) { if (!ok) throw new CorelException(message); }

        c.WithTemporaryDocument(() =>
        {
            Step("Satuan milimeter", () =>
            {
                int id = c.CreateFrame(new(10, 20, 110, 70), JatNames.Temp);
                var b = c.Peek(id)!.Bounds;
                Check(b.Near(new(10, 20, 110, 70), 0.01), $"kotak 100×50 mm terbaca {b.Width:0.###}×{b.Height:0.###} di ({b.Left:0.###}, {b.Bottom:0.###})");
                c.DeleteGenerated(id);
                Check(c.Peek(id) == null, "objek yang dihapus masih terbaca");
                return "100 × 50 mm tepat";
            });
            var body = new Outline([[new(0, 0), new(200, 0), new(200, 160), new(150, 220), new(100, 180), new(50, 220), new(0, 160)]]);
            Step("Membaca kontur kurva", () =>
            {
                int id = c.CreateCurve(body, "UJI POLA");
                var o = c.ReadOutline(id);
                Check(Math.Abs(o.Area - body.Area) < 5, $"luas {o.Area:0} mm², seharusnya {body.Area:0}");
                Check(c.Peek(id)!.HasClosedCurve, "kurva tidak dikenali tertutup");
                return $"luas {o.Area:0} mm², {o.Parts.Sum(p => p.Length)} titik";
            });
            Step("Kontur teks", () =>
            {
                int id = c.CreateText("08", new TextStyle { HeightMm = 50 }, JatNames.Temp);
                var s = c.Peek(id)!;
                Check(s.Text == "08", $"teks terbaca \"{s.Text}\"");
                Check(Math.Abs(s.Bounds.Height - 50) < 3, $"tinggi {s.Bounds.Height:0.##} mm, seharusnya sekitar 50");
                Check(c.ReadOutline(id).Parts.Count >= 2, "kontur huruf tidak terbaca");
                c.SetText(id, "10");
                Check(c.Peek(id)!.Text == "10", "isi teks tidak berubah");
                c.Resize(id, 40, 20, new(0, 0));
                Check(c.Peek(id)!.Bounds.Near(new(-20, -10, 20, 10), 0.05), "ukuran/posisi teks meleset");
                return "teks \"08\" tetap \"08\", tetap editable";
            });
            Step("Duplikat, putar, geser", () =>
            {
                int a = c.CreateFrame(new(0, 0, 100, 40), JatNames.Temp);
                int d = c.Duplicate(a);
                Check(d != a && c.Peek(d)!.Bounds.Near(c.Peek(a)!.Bounds, 0.01), "salinan tidak tepat di posisi asal");
                c.Rotate(d, 90, new(50, 20));
                Check(c.Peek(d)!.Bounds.Near(new(30, -30, 70, 70), 0.05), "rotasi 90° tidak sesuai");
                c.Move(d, 10, 5);
                Check(c.Peek(d)!.Bounds.Near(new(40, -25, 80, 75), 0.05), "pergeseran tidak sesuai");
                return "tepat dalam 0,05 mm";
            });
            Step("Cermin horizontal", () =>
            {
                int id = c.CreateCurve(new([[new(0, 0), new(100, 0), new(0, 50)]]), JatNames.Temp);
                c.MirrorHorizontal(id);
                var top = c.ReadOutline(id).Parts[0].MaxBy(p => p.Y);
                Check(Math.Abs(top.X - 100) < 0.1, "arah cermin salah");
                return "kiri menjadi kanan";
            });
            Step("Group dan Ungroup", () =>
            {
                int g = c.Group([c.CreateFrame(new(0, 0, 10, 10), JatNames.Temp), c.CreateFrame(new(20, 0, 30, 10), JatNames.Temp)], JatNames.Temp);
                Check(c.Read(g)!.Children.Count == 2, "isi Group tidak 2");
                Check(c.Peek(c.Descend(g, [1])) != null, "anak Group tidak terbaca");
                Check(c.UngroupGenerated(g).Count == 2, "Ungroup tidak mengembalikan 2 objek");
                return "2 anggota";
            });
            Step("PowerClip pada kontur", () =>
            {
                var registry = new GeneratedRegistry();
                var svc = new PowerClipService(registry);
                int pattern = c.CreateCurve(body, "UJI POLA DEPAN"), art = c.CreateFrame(new(300, 0, 500, 100), "UJI ARTWORK");
                var r = svc.Apply(c, [new() { Role = PieceRole.Front, PatternId = pattern, ArtworkIds = [art] }], 0, 0, null, default);
                Check(r.Ok, string.Join("; ", r.Failures));
                int n1 = c.ReadPage().Count;
                Check(svc.Apply(c, [new() { Role = PieceRole.Front, PatternId = pattern, ArtworkIds = [art] }], 0, 0, null, default).Ok, "pengulangan gagal");
                Check(c.ReadPage().Count == n1, "pengulangan menambah objek liar");
                Check(svc.Rollback(c) == 1 && c.Peek(pattern) != null && c.Peek(art) != null, "rollback tidak bersih");
                return "artwork masuk, kontur pola tetap, ulang dan rollback bersih";
            });
            Step("Mengeluarkan isi PowerClip", () =>
            {
                int box = c.CreateFrame(new(0, 0, 50, 50), JatNames.Temp), art = c.CreateFrame(new(0, 0, 80, 80), JatNames.Temp);
                c.PowerClip(art, box);
                Check(c.PowerClipContentCount(box) == 1, "isi PowerClip bukan 1");
                Check(c.ExtractPowerClip(box).Count == 1, "isi tidak keluar");
                return "1 objek keluar";
            });
        });
        return steps;
    }
}
