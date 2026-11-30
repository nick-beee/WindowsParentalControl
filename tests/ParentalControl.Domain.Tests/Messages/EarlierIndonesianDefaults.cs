using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Tests.Messages;

/// <summary>
/// The default texts of the removed preset "id", letter for letter as the earlier program versions stored them
/// (remove-indonesian-texts, design D1). The product keeps only their fingerprints (RetiredPreset). The source test
/// NoIndonesianTextTests does not scan the tests, so these texts can stay here.
/// </summary>
internal static class EarlierIndonesianDefaults
{
    public static IReadOnlyDictionary<string, string> Texts { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ChildMessageKeys.LimitWarn] =
            "Sisa waktu layar harian Anda tinggal {minutes} menit lagi. Harap simpan semua pekerjaan Anda.",
        [ChildMessageKeys.CurfewWarn] =
            "Waktu penggunaan yang diizinkan akan berakhir pada pukul {curfew_end} ({minutes} menit lagi). Harap simpan pekerjaan Anda.",
        [ChildMessageKeys.LimitReached] =
            "Batas waktu layar harian Anda telah habis. Sesi Anda akan ditutup sekarang.",
        [ChildMessageKeys.CurfewReached] =
            "Waktu penggunaan yang diizinkan telah berakhir (jam malam). Sesi Anda akan ditutup sekarang.",
        [ChildMessageKeys.LoginDeniedLimit] =
            "Login ditolak: Batas waktu layar harian telah tercapai.",
        [ChildMessageKeys.LoginDeniedCurfew] =
            "Login ditolak: Di luar jadwal jam yang diizinkan.",
        [ChildMessageKeys.RemoteLock] =
            "Waktunya istirahat. Komputer akan segera dikunci oleh administrator.",
        [ChildMessageKeys.BonusGranted] =
            "Administrator telah menambahkan +{minutes} menit waktu layar untuk Anda!",
        [ChildMessageKeys.CategoryWarn] =
            "Waktu {name} akan habis dalam {minutes} menit. Setelah itu program {name} dijeda, tidak ditutup. Harap simpan progres Anda.",
        [ChildMessageKeys.CategorySuspended] =
            "Waktu {name} untuk hari ini sudah habis. Program {name} dijeda, tidak ditutup. Program berlanjut besok atau setelah menit bonus.",
        [ChildMessageKeys.BreakWarn] =
            "Waktu istirahat dalam {minutes} menit. Harap simpan pekerjaan Anda. Program Anda tetap terbuka.",
        [ChildMessageKeys.BreakStart] =
            "Waktunya istirahat! Komputer dikunci sekarang selama {minutes} menit, sampai pukul {break_end}. Program Anda tetap terbuka.",
        [ChildMessageKeys.BreakRunning] =
            "Istirahat berlangsung sampai pukul {break_end} ({minutes} menit lagi). Komputer dikunci kembali.",
        [ChildMessageKeys.ProgramBlocked] =
            "{name} diblokir di komputer ini. Tanya orang tuamu jika kamu membutuhkan program ini.",
        [ChildMessageKeys.PromptResponsePresets] =
            "Sebentar lagi selesai game\nSedang tugas sekolah\nOke, segera logout\nTanggung, minta waktu 5 menit lagi",
    };

    /// <summary>A stored state of an install with the preset "id" and no edited text.</summary>
    public static Dictionary<string, string?> Stored() => Texts.ToDictionary(p => p.Key, p => (string?)p.Value);
}
