#!/usr/bin/env dotnet
#:property TargetFramework=net11.0-windows10.0.22621.0
#:property WindowsAppSDKSelfContained=true
#:package Microsoft.UI.Reactor@0.1.0-preview.18
#:package Microsoft.Identity.Client@4.93.0
#:package System.Security.Cryptography.ProtectedData@11.0.0
#:include GraphReminders.cs

using Microsoft.Identity.Client;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

ReactorApp.Run<ReminderApp>("リマインダー", width: 560, height: 760);

sealed class ReminderApp : Component
{
    static readonly string[] RepeatLabels = ["なし", "毎日", "平日", "毎週", "毎月"];
    static readonly IReadOnlyList<ReminderListItem> NoItems = [];

    static TimeSpan InitialTime()
    {
        var minutes = (int)Math.Ceiling(ReminderGraph.TokyoNow().TimeOfDay.TotalMinutes);
        if (minutes >= 24 * 60)
        {
            minutes = 0;
        }

        return TimeSpan.FromMinutes(minutes);
    }

    public override Element Render()
    {
        var client = UseRef(new ReminderClient());
        var (clientId, setClientId) = UseState(client.Current.LoadClientId());
        var (message, setMessage) = UseState("");
        var (date, setDate) = UseState(DateTimeOffset.Now);
        var (time, setTime) = UseState(InitialTime());
        var (repeatIndex, setRepeatIndex) = UseState(0);
        var (items, setItems) = UseState(NoItems, true);
        var (error, setError) = UseState<string?>("", true);
        var (busy, setBusy) = UseState(false, true);
        var (signedIn, setSignedIn) = UseState(false, true);

        UseEffect(() =>
        {
            if (Guid.TryParse(client.Current.LoadClientId(), out _))
            {
                _ = ReloadAsync(client.Current, client.Current.LoadClientId(), interactive: false, setItems, setError, setBusy, setSignedIn);
            }

            return () => { };
        });

        return ScrollView(VStack(12,
            Heading("リマインダー"),
            TextBlock("Outlook予定表に通知専用の予定を作る。通知はOutlookが出す。").Opacity(0.7),
            TextBox(clientId, setClientId, placeholderText: "00000000-0000-0000-0000-000000000000", header: "クライアントID")
                .AutomationName("クライアントID"),
            HStack(8,
                Button("サインイン", () =>
                {
                    client.Current.SaveClientId(clientId);
                    _ = ReloadAsync(client.Current, clientId.Trim(), interactive: true, setItems, setError, setBusy, setSignedIn);
                }).IsEnabled(!busy),
                Button("再読み込み", () =>
                {
                    _ = ReloadAsync(client.Current, clientId.Trim(), interactive: true, setItems, setError, setBusy, setSignedIn);
                }).IsEnabled(!busy)
            ),
            TextBox(message, setMessage, placeholderText: "薬を飲む", header: "文言")
                .AutomationName("文言"),
            DatePicker(date, setDate),
            TimePicker(time, setTime),
            ComboBox(RepeatLabels, repeatIndex, setRepeatIndex).Header("繰り返し"),
            Button("登録", () =>
            {
                _ = RegisterAsync(client.Current, clientId.Trim(), message, date, time, (RepeatKind)repeatIndex, setItems, setError, setBusy, setSignedIn);
            }).IsEnabled(!busy),
            When(!string.IsNullOrWhiteSpace(error), () => InfoBar("失敗", error).Error()),
            TextBlock(signedIn ? "サインイン済み" : "未サインイン").Opacity(0.7),
            VStack(8, items.Select(item =>
                HStack(8,
                    TextBlock($"{item.WhenText}  {item.RepeatText}  {item.Text}").Width(360),
                    Button("削除", () =>
                    {
                        _ = DeleteAsync(client.Current, clientId.Trim(), item.Id, setItems, setError, setBusy, setSignedIn);
                    }).IsEnabled(!busy).AutomationName($"削除 {item.Text}")
                ).WithKey(item.Id)
            ).ToArray())
        ).Padding(24));
    }

    static async Task ReloadAsync(
        ReminderClient client,
        string clientId,
        bool interactive,
        Action<IReadOnlyList<ReminderListItem>> setItems,
        Action<string?> setError,
        Action<bool> setBusy,
        Action<bool> setSignedIn)
    {
        setBusy(true);
        setError("");
        try
        {
            if (interactive)
            {
                client.SaveClientId(clientId);
            }

            var items = await client.ListAsync(clientId, interactive);
            setItems(items);
            setSignedIn(true);
        }
        catch (MsalUiRequiredException) when (!interactive)
        {
            setSignedIn(false);
        }
        catch (Exception ex)
        {
            setSignedIn(false);
            setError(ex.Message);
        }
        finally
        {
            setBusy(false);
        }
    }

    static async Task RegisterAsync(
        ReminderClient client,
        string clientId,
        string message,
        DateTimeOffset date,
        TimeSpan time,
        RepeatKind repeat,
        Action<IReadOnlyList<ReminderListItem>> setItems,
        Action<string?> setError,
        Action<bool> setBusy,
        Action<bool> setSignedIn)
    {
        setBusy(true);
        setError("");
        try
        {
            client.SaveClientId(clientId);
            var local = date.LocalDateTime;
            var wall = new DateTime(local.Year, local.Month, local.Day, time.Hours, time.Minutes, 0, DateTimeKind.Unspecified);
            await client.CreateAsync(clientId, message, wall, repeat);
            setItems(await client.ListAsync(clientId, interactive: true));
            setSignedIn(true);
        }
        catch (Exception ex)
        {
            setError(ex.Message);
        }
        finally
        {
            setBusy(false);
        }
    }

    static async Task DeleteAsync(
        ReminderClient client,
        string clientId,
        string id,
        Action<IReadOnlyList<ReminderListItem>> setItems,
        Action<string?> setError,
        Action<bool> setBusy,
        Action<bool> setSignedIn)
    {
        setBusy(true);
        setError("");
        try
        {
            await client.DeleteAsync(clientId, id);
            setItems(await client.ListAsync(clientId, interactive: true));
            setSignedIn(true);
        }
        catch (Exception ex)
        {
            setError(ex.Message);
        }
        finally
        {
            setBusy(false);
        }
    }
}
