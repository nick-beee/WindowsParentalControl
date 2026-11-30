using System.Text.RegularExpressions;

namespace ParentalControl.Domain.Tests;

/// <summary>
/// Spec child-messages "No Indonesian text in the product" (remove-indonesian-texts, design D6). The fork took
/// Indonesian texts from upstream (#85). This static scan fails if a typical Indonesian word is in a product source:
/// each .cs, .xaml, .ts, .tsx and .iss file below src/, web/admin/src/ and installer/. It reads code, strings and
/// comments. The tests are not scanned, so they can keep the earlier Indonesian texts (EarlierIndonesianDefaults).
/// </summary>
public class NoIndonesianTextTests
{
    private static readonly string[] Roots = { "src", "web/admin/src", "installer" };
    private static readonly string[] Extensions = { ".cs", ".xaml", ".ts", ".tsx", ".iss" };
    private static readonly string[] SkippedFolders = { "bin", "obj", "node_modules", "dist" };

    /// <summary>Typical Indonesian words. The match ignores letter case and finds whole words only.</summary>
    private static readonly string[] Words =
    {
        "perintah", "kirim", "terkirim", "anak", "menit", "detik", "waktu", "jadwal", "simpan", "tersimpan",
        "peringatan", "layar", "dikunci", "terkunci", "kunci", "berhasil", "gagal", "tangkapan", "istirahat",
        "tersedia", "tampilkan", "bantuan", "cek", "sisa", "pengguna", "pesan", "tidak", "untuk", "dengan", "sudah",
        "belum", "telah", "akan", "harus", "sedang", "silakan", "anda", "kamu", "pembaruan", "unduh", "unduhan",
        "diunduh", "setujui", "disetujui", "tolak", "ditolak", "permintaan", "alasan", "pengecualian", "tanggal",
        "hapus", "tambah", "ditambahkan", "menambahkan", "mulai", "dimulai", "selesai", "khusus", "hari", "harian",
        "sesi", "komputer", "orang", "berlaku", "kuota", "gunakan", "pilih", "ketik", "menunggu", "ditutup",
        "pemberitahuan", "keamanan", "dijalankan", "ditemukan", "kesalahan", "senin", "selasa", "rabu", "kamis",
        "jumat", "sabtu", "minggu", "yang", "dari", "atau", "dalam", "sampai", "selama", "pukul", "bisa", "jika",
        "tetap", "berakhir", "habis", "diakhiri", "nonaktif", "berjalan", "terbaru", "dijeda", "berlanjut",
        "diizinkan", "diblokir", "terbatas", "terdaftar", "pekerjaan", "harap", "mohon", "pekan", "sekolah",
        "sekarang", "segera", "kembali", "tanya", "mendesak", "sebentar", "tugas", "makan", "tidur", "aturan",
        "melanggar", "bahasa",
    };

    /// <summary>
    /// Permitted false positives: a path relative to the repository root and a word in lowercase. Each entry needs a
    /// reason in a comment.
    /// </summary>
    private static readonly HashSet<(string File, string Word)> Allowed = new();

    private static readonly Regex Pattern = new(
        @"(?<![\p{L}\p{Nd}_])(" + string.Join("|", Words.OrderByDescending(w => w.Length)) + @")(?![\p{L}\p{Nd}_])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Fact]
    public void ProductSourcesHaveNoIndonesianWord()
    {
        var findings = new List<string>();
        foreach (var (file, lineNo, line) in SourceLines())
        {
            foreach (Match match in Pattern.Matches(line))
            {
                var word = match.Value.ToLowerInvariant();
                if (!Allowed.Contains((file, word)))
                    findings.Add($"{file}:{lineNo}: \"{match.Value}\": {line.Trim()}");
            }
        }
        Assert.True(findings.Count == 0, "Indonesian words in product sources:" + Environment.NewLine + string.Join(Environment.NewLine, findings));
    }

    [Fact]
    public void TheScanFindsTheSources()
    {
        var files = SourceLines().Select(l => l.File).Distinct().ToList();
        Assert.True(files.Count >= 300, $"The scan found only {files.Count} files.");
        Assert.Contains("src/ParentalControl.Core/Services/TelegramBotService.cs", files);
        Assert.Contains("src/ParentalControl.Admin/Views/UserDetailView.xaml", files);
        Assert.Contains("web/admin/src/i18n/de.ts", files);
        Assert.Contains("installer/ParentalControl.iss", files);
    }

    [Theory]
    [InlineData("return \"Jadwal berhasil disimpan.\";", "Jadwal")]
    [InlineData("<Button Content=\"Simpan\" />", "Simpan")]
    [InlineData("// Peringatan Jam Malam", "Peringatan")]
    [InlineData("text = $\"{x} menit\";", "menit")]
    public void TheMatcherFindsAPlantedWord(string line, string word) =>
        Assert.Equal(word, Pattern.Match(line).Value);

    [Theory]
    [InlineData("var jadwalId = 1;")]
    [InlineData("Die Minuten pro Tag müssen zwischen 1 und 1440 liegen.")]
    [InlineData("The schedule is saved.")]
    public void TheMatcherIgnoresPartsOfWordsAndOtherLanguages(string line) =>
        Assert.DoesNotMatch(Pattern, line);

    private static IEnumerable<(string File, int LineNo, string Line)> SourceLines()
    {
        var root = RepoRoot();
        foreach (var top in Roots)
        {
            var dir = Path.Combine(root, top);
            var files = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                .Where(p => Extensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
                .Where(p => !Path.GetRelativePath(dir, p).Split('/', '\\').Any(part => SkippedFolders.Contains(part, StringComparer.OrdinalIgnoreCase)))
                .OrderBy(p => p, StringComparer.Ordinal);
            foreach (var path in files)
            {
                var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                var lines = File.ReadAllLines(path);
                for (var i = 0; i < lines.Length; i++)
                    yield return (relative, i + 1, lines[i]);
            }
        }
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ParentalControl.slnx")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException($"Cannot find the repository root above {AppContext.BaseDirectory}.");
    }
}
