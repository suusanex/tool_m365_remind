using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Identity.Client;

public enum RepeatKind
{
    None,
    Daily,
    Weekdays,
    Weekly,
    Monthly,
}

public sealed record ReminderListItem(string Id, string Text, string WhenText, string RepeatText);

public readonly record struct TokyoClock(DateTime Date, TimeSpan Time);

public static class ReminderGraph
{
    public const string SubjectPrefix = "[R] ";
    public const string TimeZoneId = "Tokyo Standard Time";
    public static readonly string[] Scopes = ["Calendars.ReadWrite"];
    static readonly string[] WeekdayNames = ["monday", "tuesday", "wednesday", "thursday", "friday"];

    internal static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string BuildEventJson(string message, DateTime wallClock, RepeatKind repeat, DateTime nowTokyo)
    {
        var subject = NormalizeSubject(message);
        if (repeat == RepeatKind.None && wallClock < CurrentMinute(nowTokyo))
        {
            throw new InvalidOperationException("単発の通知は、東京の現在の分より前には登録できない。");
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("subject", subject);
            WriteDateTime(writer, "start", wallClock);
            WriteDateTime(writer, "end", wallClock.AddMinutes(5));
            writer.WriteBoolean("isReminderOn", true);
            writer.WriteNumber("reminderMinutesBeforeStart", 0);
            writer.WriteString("showAs", "free");
            if (repeat != RepeatKind.None)
            {
                writer.WritePropertyName("recurrence");
                WriteRecurrence(writer, wallClock, repeat);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static IReadOnlyList<ReminderListItem> SelectReminders(string pageJson)
    {
        using var document = JsonDocument.Parse(pageJson);
        if (!document.RootElement.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("予定一覧の応答に value がない。");
        }

        var items = new List<ReminderListItem>();
        foreach (var item in value.EnumerateArray())
        {
            var subject = item.TryGetProperty("subject", out var subjectValue) ? subjectValue.GetString() ?? "" : "";
            if (!subject.StartsWith(SubjectPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (!item.TryGetProperty("id", out var idValue) || string.IsNullOrWhiteSpace(idValue.GetString()))
            {
                throw new InvalidOperationException("リマインダー予定の id がない。");
            }

            items.Add(new ReminderListItem(
                idValue.GetString()!,
                subject[SubjectPrefix.Length..],
                ReadWhen(item),
                ReadRepeat(item)));
        }

        return items
            .OrderBy(item => item.WhenText, StringComparer.Ordinal)
            .ToArray();
    }

    public static DateTime TokyoNow()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
    }

    public static DateTime CurrentMinute(DateTime nowTokyo) =>
        new(nowTokyo.Year, nowTokyo.Month, nowTokyo.Day, nowTokyo.Hour, nowTokyo.Minute, 0, DateTimeKind.Unspecified);

    public static TokyoClock InitialClock(DateTime nowTokyo)
    {
        var minutes = (int)Math.Ceiling(nowTokyo.TimeOfDay.TotalMinutes);
        var day = nowTokyo.Date;
        if (minutes >= 24 * 60)
        {
            day = day.AddDays(1);
            minutes = 0;
        }

        return new TokyoClock(day, TimeSpan.FromMinutes(minutes));
    }

    public static DateTimeOffset TokyoDate(DateTime day)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        var unspecified = DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, zone.GetUtcOffset(unspecified));
    }

    static string NormalizeSubject(string message)
    {
        var text = (message ?? "").Trim();
        if (text.StartsWith(SubjectPrefix, StringComparison.Ordinal))
        {
            text = text[SubjectPrefix.Length..].Trim();
        }

        if (text.Length == 0)
        {
            throw new InvalidOperationException("通知の文言を入力してほしい。");
        }

        if (text.Length > 240)
        {
            throw new InvalidOperationException("通知の文言が長すぎる。240文字以内にしてほしい。");
        }

        return SubjectPrefix + text;
    }

    static void WriteDateTime(Utf8JsonWriter writer, string name, DateTime wallClock)
    {
        writer.WriteStartObject(name);
        writer.WriteString("dateTime", wallClock.ToString("yyyy-MM-ddTHH:mm:ss"));
        writer.WriteString("timeZone", TimeZoneId);
        writer.WriteEndObject();
    }

    static void WriteRecurrence(Utf8JsonWriter writer, DateTime wallClock, RepeatKind repeat)
    {
        writer.WriteStartObject();
        writer.WriteStartObject("pattern");
        writer.WriteNumber("interval", 1);
        switch (repeat)
        {
            case RepeatKind.Daily:
                writer.WriteString("type", "daily");
                break;
            case RepeatKind.Weekdays:
                writer.WriteString("type", "weekly");
                WriteDays(writer, WeekdayNames);
                break;
            case RepeatKind.Weekly:
                writer.WriteString("type", "weekly");
                WriteDays(writer, [ToGraphDay(wallClock.DayOfWeek)]);
                break;
            case RepeatKind.Monthly:
                writer.WriteString("type", "absoluteMonthly");
                writer.WriteNumber("dayOfMonth", wallClock.Day);
                break;
            default:
                throw new InvalidOperationException("未対応の繰り返しです。");
        }

        writer.WriteEndObject();
        writer.WriteStartObject("range");
        writer.WriteString("type", "noEnd");
        writer.WriteString("startDate", wallClock.ToString("yyyy-MM-dd"));
        writer.WriteString("recurrenceTimeZone", TimeZoneId);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    static void WriteDays(Utf8JsonWriter writer, string[] days)
    {
        writer.WriteStartArray("daysOfWeek");
        foreach (var day in days)
        {
            writer.WriteStringValue(day);
        }

        writer.WriteEndArray();
    }

    static string ToGraphDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Sunday => "sunday",
        DayOfWeek.Monday => "monday",
        DayOfWeek.Tuesday => "tuesday",
        DayOfWeek.Wednesday => "wednesday",
        DayOfWeek.Thursday => "thursday",
        DayOfWeek.Friday => "friday",
        DayOfWeek.Saturday => "saturday",
        _ => throw new InvalidOperationException("曜日が不正です。"),
    };

    static string ReadWhen(JsonElement item)
    {
        if (!item.TryGetProperty("start", out var start) || !start.TryGetProperty("dateTime", out var dateTime))
        {
            return "";
        }

        var text = dateTime.GetString() ?? "";
        var fraction = text.IndexOf('.');
        return fraction >= 0 ? text[..fraction] : text;
    }

    static string ReadRepeat(JsonElement item)
    {
        if (!item.TryGetProperty("recurrence", out var recurrence) || recurrence.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return "なし";
        }

        if (!recurrence.TryGetProperty("pattern", out var pattern) || !pattern.TryGetProperty("type", out var typeValue))
        {
            return "繰り返し";
        }

        var type = typeValue.GetString();
        if (type == "daily")
        {
            return "毎日";
        }

        if (type == "absoluteMonthly")
        {
            return "毎月";
        }

        if (type == "weekly" && pattern.TryGetProperty("daysOfWeek", out var days) && days.ValueKind == JsonValueKind.Array)
        {
            var names = days.EnumerateArray().Select(day => day.GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.SetEquals(WeekdayNames))
            {
                return "平日";
            }

            return "毎週";
        }

        return type ?? "繰り返し";
    }
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class ReminderClient
{
    const string FilteredUrl = "https://graph.microsoft.com/v1.0/me/events?$select=id,subject,start,recurrence,isReminderOn,reminderMinutesBeforeStart&$top=100&$filter=startswith(subject%2C%27%5BR%5D%20%27)";
    const string UnfilteredUrl = "https://graph.microsoft.com/v1.0/me/events?$select=id,subject,start,recurrence,isReminderOn,reminderMinutesBeforeStart&$top=100";

    readonly string directory;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public ReminderClient()
    {
        directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "tool_m365_remind");
    }

    public string LoadClientId()
    {
        var path = SettingsPath();
        if (!File.Exists(path))
        {
            return "";
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.TryGetProperty("clientId", out var value) ? value.GetString() ?? "" : "";
    }

    public void SaveClientId(string clientId)
    {
        Directory.CreateDirectory(directory);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, ReminderGraph.WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("clientId", clientId.Trim());
            writer.WriteEndObject();
        }

        File.WriteAllText(SettingsPath(), Encoding.UTF8.GetString(stream.ToArray()));
    }

    public async Task<IReadOnlyList<ReminderListItem>> ListAsync(string clientId, bool interactive)
    {
        var token = await TokenAsync(clientId, interactive);
        var first = await GetCollectionAsync(FilteredUrl, token);
        var pages = first.Pages;
        if (first.FilterRejected)
        {
            Log("件名フィルタが拒否されたため、選択項目だけを読んで印のある予定に絞る。");
            var fallback = await GetCollectionAsync(UnfilteredUrl, token);
            if (fallback.FilterRejected)
            {
                throw new InvalidOperationException("予定一覧を取得できなかった。");
            }

            pages = fallback.Pages;
        }

        return pages.SelectMany(ReminderGraph.SelectReminders).OrderBy(item => item.WhenText, StringComparer.Ordinal).ToArray();
    }

    public async Task CreateAsync(string clientId, string message, DateTime wallClock, RepeatKind repeat)
    {
        var json = ReminderGraph.BuildEventJson(message, wallClock, repeat, ReminderGraph.TokyoNow());
        var token = await TokenAsync(clientId, interactive: true);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://graph.microsoft.com/v1.0/me/events")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        AddHeaders(request, token);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            throw await GraphExceptionAsync(response);
        }
    }

    public async Task DeleteAsync(string clientId, string id)
    {
        var token = await TokenAsync(clientId, interactive: true);
        using var request = new HttpRequestMessage(HttpMethod.Delete, "https://graph.microsoft.com/v1.0/me/events/" + Uri.EscapeDataString(id));
        AddHeaders(request, token);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            throw await GraphExceptionAsync(response);
        }
    }

    async Task<(bool FilterRejected, IReadOnlyList<string> Pages)> GetCollectionAsync(string url, string token)
    {
        var pages = new List<string>();
        var next = url;
        while (!string.IsNullOrWhiteSpace(next))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, next);
            AddHeaders(request, token);
            using var response = await http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (response.StatusCode == System.Net.HttpStatusCode.BadRequest && pages.Count == 0 && next == url && url == FilteredUrl)
            {
                Log("件名フィルタは HTTP 400 で拒否された。");
                return (true, pages);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw GraphException(response.StatusCode, body);
            }

            pages.Add(body);
            using var document = JsonDocument.Parse(body);
            next = document.RootElement.TryGetProperty("@odata.nextLink", out var link) ? link.GetString() : null;
        }

        return (false, pages);
    }

    async Task<string> TokenAsync(string clientId, bool interactive)
    {
        if (!Guid.TryParse(clientId, out _))
        {
            throw new InvalidOperationException("EntraのクライアントID（GUID）を入力してほしい。");
        }

        var app = PublicClientApplicationBuilder.Create(clientId.Trim())
            .WithAuthority(AzureCloudInstance.AzurePublic, AadAuthorityAudience.AzureAdMultipleOrgs)
            .WithRedirectUri("https://login.microsoftonline.com/common/oauth2/nativeclient")
            .Build();
        AttachCache(app);

        var accounts = await app.GetAccountsAsync();
        try
        {
            var silent = await app.AcquireTokenSilent(ReminderGraph.Scopes, accounts.FirstOrDefault()).ExecuteAsync();
            return silent.AccessToken;
        }
        catch (MsalUiRequiredException) when (interactive)
        {
            var result = await app.AcquireTokenInteractive(ReminderGraph.Scopes)
                .WithUseEmbeddedWebView(false)
                .ExecuteAsync();
            return result.AccessToken;
        }
    }

    void AttachCache(IPublicClientApplication app)
    {
        app.UserTokenCache.SetBeforeAccess(args =>
        {
            var path = CachePath();
            if (!File.Exists(path))
            {
                return;
            }

            var unprotected = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            args.TokenCache.DeserializeMsalV3(unprotected);
        });
        app.UserTokenCache.SetAfterAccess(args =>
        {
            if (!args.HasStateChanged)
            {
                return;
            }

            Directory.CreateDirectory(directory);
            var protectedBytes = ProtectedData.Protect(args.TokenCache.SerializeMsalV3(), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(CachePath(), protectedBytes);
        });
    }

    static void AddHeaders(HttpRequestMessage request, string token)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("Prefer", "outlook.timezone=\"Tokyo Standard Time\"");
    }

    static async Task<InvalidOperationException> GraphExceptionAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return GraphException(response.StatusCode, body);
    }

    static InvalidOperationException GraphException(System.Net.HttpStatusCode status, string body)
    {
        var message = ReadGraphErrorMessage(body);
        var text = string.IsNullOrWhiteSpace(message)
            ? $"Graph APIが失敗した（HTTP {(int)status}）。"
            : $"Graph APIが失敗した（HTTP {(int)status}）: {message}";
        Log(text);
        return new InvalidOperationException(text);
    }

    static string ReadGraphErrorMessage(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var message))
            {
                return message.GetString() ?? "";
            }
        }
        catch (JsonException)
        {
        }

        return "";
    }

    static void Log(string message)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "tool_m365_remind");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "error.log"), $"{DateTimeOffset.Now:o} {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }

    string SettingsPath() => Path.Combine(directory, "settings.json");
    string CachePath() => Path.Combine(directory, "msal-cache.bin");

}
