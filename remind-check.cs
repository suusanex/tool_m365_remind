#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:package Microsoft.Identity.Client@4.93.0
#:package System.Security.Cryptography.ProtectedData@11.0.0
#:include GraphReminders.cs

var now = new DateTime(2026, 12, 5, 12, 0, 0);
var future = new DateTime(2026, 12, 6, 21, 0, 0);

var once = ReminderGraph.BuildEventJson("薬を飲む", future, RepeatKind.None, now);
Require(once.Contains("\"subject\":\"[R] 薬を飲む\"", StringComparison.Ordinal), "subject");
Require(once.Contains("\"timeZone\":\"Tokyo Standard Time\"", StringComparison.Ordinal), "timezone");
Require(once.Contains("\"dateTime\":\"2026-12-06T21:00:00\"", StringComparison.Ordinal), "start");
Require(once.Contains("\"dateTime\":\"2026-12-06T21:05:00\"", StringComparison.Ordinal), "end");
Require(once.Contains("\"isReminderOn\":true", StringComparison.Ordinal), "reminder on");
Require(once.Contains("\"reminderMinutesBeforeStart\":0", StringComparison.Ordinal), "reminder minutes");
Require(once.Contains("\"showAs\":\"free\"", StringComparison.Ordinal), "showAs");
Require(!once.Contains("recurrence", StringComparison.Ordinal), "no recurrence");
Require(!once.Contains("categories", StringComparison.Ordinal), "no categories");

var prefixed = ReminderGraph.BuildEventJson("[R] 薬を飲む", future, RepeatKind.None, now);
Require(prefixed.Contains("\"subject\":\"[R] 薬を飲む\"", StringComparison.Ordinal), "prefix once");

var weekdays = ReminderGraph.BuildEventJson("出勤", future, RepeatKind.Weekdays, now);
Require(weekdays.Contains("\"type\":\"weekly\"", StringComparison.Ordinal), "weekly");
Require(weekdays.Contains("\"type\":\"noEnd\"", StringComparison.Ordinal), "noEnd");
Require(weekdays.Contains("monday", StringComparison.Ordinal) && weekdays.Contains("friday", StringComparison.Ordinal), "weekdays");

var sunday = new DateTime(2026, 12, 6, 9, 0, 0);
var weekly = ReminderGraph.BuildEventJson("ごみ", sunday, RepeatKind.Weekly, now);
Require(weekly.Contains("sunday", StringComparison.Ordinal), "sunday");
Require(!weekly.Contains("monday", StringComparison.Ordinal), "weekly is one day");

var monthly = ReminderGraph.BuildEventJson("家賃", future, RepeatKind.Monthly, now);
Require(monthly.Contains("\"type\":\"absoluteMonthly\"", StringComparison.Ordinal), "monthly type");
Require(monthly.Contains("\"dayOfMonth\":6", StringComparison.Ordinal), "day of month");

ExpectThrow(() => ReminderGraph.BuildEventJson("  ", future, RepeatKind.None, now));
ExpectThrow(() => ReminderGraph.BuildEventJson("遅れた", now.AddHours(-2), RepeatKind.None, now));
ExpectThrow(() => ReminderGraph.BuildEventJson("前の分", new DateTime(2026, 12, 5, 11, 59, 0), RepeatKind.None, new DateTime(2026, 12, 5, 12, 0, 10)));
var currentMinute = ReminderGraph.BuildEventJson("今", new DateTime(2026, 12, 5, 12, 0, 0), RepeatKind.None, new DateTime(2026, 12, 5, 12, 0, 40));
Require(currentMinute.Contains("2026-12-05T12:00:00", StringComparison.Ordinal), "current minute allowed");
var rolled = ReminderGraph.InitialClock(new DateTime(2026, 12, 5, 23, 59, 30));
Require(rolled.Date == new DateTime(2026, 12, 6) && rolled.Time == TimeSpan.Zero, "midnight rolls the date");
var sameMinute = ReminderGraph.InitialClock(new DateTime(2026, 12, 5, 23, 59, 0));
Require(sameMinute.Date == new DateTime(2026, 12, 5) && sameMinute.Time == new TimeSpan(23, 59, 0), "exact minute stays");
var pastSeries = ReminderGraph.BuildEventJson("遅れた繰り返し", now.AddHours(-2), RepeatKind.Daily, now);
Require(pastSeries.Contains("\"type\":\"daily\"", StringComparison.Ordinal), "past series allowed");

var page = """
{"value":[
  {"id":"other","subject":"会議","start":{"dateTime":"2026-12-06T09:00:00"}},
  {"id":"one","subject":"[R] 薬を飲む","start":{"dateTime":"2026-12-06T21:00:00.0000000"},"recurrence":null},
  {"id":"series","subject":"[R] 出勤","start":{"dateTime":"2026-12-07T09:00:00"},"recurrence":{"pattern":{"type":"weekly","daysOfWeek":["monday","tuesday","wednesday","thursday","friday"]}}}
]}
""";
var items = ReminderGraph.SelectReminders(page);
Require(items.Count == 2, "only marked");
Require(items[0].Text == "薬を飲む" && items[0].RepeatText == "なし", "one shot row");
Require(items[1].Text == "出勤" && items[1].RepeatText == "平日" && items[1].Id == "series", "series row");

Console.WriteLine("remind-check ok");

static void Require(bool condition, string name)
{
    if (!condition)
    {
        throw new InvalidOperationException("check failed: " + name);
    }
}

static void ExpectThrow(Action action)
{
    try
    {
        action();
    }
    catch (InvalidOperationException)
    {
        return;
    }

    throw new InvalidOperationException("expected InvalidOperationException");
}
