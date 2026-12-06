using System.IO;
using System.Text.Json;

namespace StardewPilot.Memory;

internal sealed partial class MemoryStore
{
    private string HolidayFolder => Path.Combine(this.FarmFolder, "holiday");
    private string HolidayStatusPath => Path.Combine(this.HolidayFolder, "contract.json");
    private string HolidayDraftPath => Path.Combine(this.HolidayFolder, "draft.json");
    private string HolidayMailPath(string date) => Path.Combine(this.HolidayFolder, "mail", date + ".json");

    public HolidayStatus? ReadHolidayStatus() => this.ReadJson<HolidayStatus>(this.HolidayStatusPath);
    public HolidayContract? ReadHolidayDraft() => this.ReadJson<HolidayContract>(this.HolidayDraftPath);
    public HolidayHomecoming? ReadHomecoming(string date) => this.ReadJson<HolidayHomecoming>(this.HolidayMailPath(date));
    public bool WriteHolidayStatus(HolidayStatus status) => this.WriteImmediate(this.HolidayStatusPath, Serialize(status));
    public bool WriteHolidayDraft(HolidayContract draft) => this.WriteImmediate(this.HolidayDraftPath, Serialize(draft));
    public bool DraftMatches(HolidayContract draft) => this.ReadHolidayDraft() is { } current && Serialize(current) == Serialize(draft);
    public string HolidayReportPath(string date) => Path.Combine(this.HolidayFolder, date + "-report.md");
    public string ReadHolidayReport(string date) => this.Read(this.HolidayReportPath(date));
    public bool WriteHolidayReport(string date, string report, HolidayHomecoming mail) =>
        this.WriteImmediate(this.HolidayReportPath(date), report + "\n") && this.WriteImmediate(this.HolidayMailPath(date), Serialize(mail));

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, DailyFacts.Json);
}
