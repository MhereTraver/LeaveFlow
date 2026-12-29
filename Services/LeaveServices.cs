using System.Text;
using LeaveFlow.Models;

namespace LeaveFlow.Services;

public static class LeaveCalculator
{
    public static HashSet<DayOfWeek> ParseWorkingDays(string? csv)
    {
        var result = new HashSet<DayOfWeek>();
        if (!string.IsNullOrWhiteSpace(csv))
        {
            foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(part, out var d) && d >= 0 && d <= 6)
                    result.Add((DayOfWeek)d);
            }
        }
        if (result.Count == 0)
        {
            result.Add(DayOfWeek.Monday);
            result.Add(DayOfWeek.Tuesday);
            result.Add(DayOfWeek.Wednesday);
            result.Add(DayOfWeek.Thursday);
            result.Add(DayOfWeek.Friday);
        }
        return result;
    }

    public static decimal CalculateWorkingDays(
        DateOnly start,
        DateOnly end,
        HalfDayMode halfDayMode,
        HashSet<DayOfWeek> workingDays,
        HashSet<DateOnly> holidays)
    {
        if (end < start) return 0;

        if (halfDayMode != HalfDayMode.None)
        {
            if (start != end) return 0;
            return workingDays.Contains(start.DayOfWeek) && !holidays.Contains(start) ? 0.5m : 0m;
        }

        decimal total = 0;
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            if (workingDays.Contains(d.DayOfWeek) && !holidays.Contains(d))
                total += 1m;
        }
        return total;
    }

    public static List<object> GetDayBreakdown(
        DateOnly start,
        DateOnly end,
        HalfDayMode halfDayMode,
        HashSet<DayOfWeek> workingDays,
        Dictionary<DateOnly, string> holidayMap)
    {
        var list = new List<object>();
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            var isHoliday = holidayMap.TryGetValue(d, out var holidayName);
            var isWorkday = workingDays.Contains(d.DayOfWeek);
            var status = isHoliday ? "holiday" : !isWorkday ? "weekend" : (halfDayMode != HalfDayMode.None && start == end ? "halfday" : "workday");
            list.Add(new
            {
                date = d.ToString("yyyy-MM-dd"),
                dayOfWeek = d.DayOfWeek.ToString(),
                status,
                holidayName,
                countedDays = status == "workday" ? 1m : status == "halfday" ? 0.5m : 0m
            });
        }
        return list;
    }
}

public static class HolidayPresets
{
    public static List<PublicHoliday> GetPreset(string code, int year)
    {
        code = (code ?? "ZA").ToUpperInvariant();
        return code switch
        {
            "ZA" => new List<PublicHoliday>
            {
                H("New Year's Day", year, 1, 1, true, "ZA"),
                H("Human Rights Day", year, 3, 21, true, "ZA"),
                H("Good Friday", EasterSunday(year).AddDays(-2), false, "ZA"),
                H("Family Day", EasterSunday(year).AddDays(1), false, "ZA"),
                H("Freedom Day", year, 4, 27, true, "ZA"),
                H("Workers' Day", year, 5, 1, true, "ZA"),
                H("Youth Day", year, 6, 16, true, "ZA"),
                H("National Women's Day", year, 8, 9, true, "ZA"),
                H("Heritage Day", year, 9, 24, true, "ZA"),
                H("Day of Reconciliation", year, 12, 16, true, "ZA"),
                H("Christmas Day", year, 12, 25, true, "ZA"),
                H("Day of Goodwill", year, 12, 26, true, "ZA"),
            },
            "US" => new List<PublicHoliday>
            {
                H("New Year's Day", year, 1, 1, true, "US"),
                H("MLK Jr. Day", NthWeekday(year, 1, DayOfWeek.Monday, 3), false, "US"),
                H("Presidents' Day", NthWeekday(year, 2, DayOfWeek.Monday, 3), false, "US"),
                H("Memorial Day", LastWeekday(year, 5, DayOfWeek.Monday), false, "US"),
                H("Juneteenth", year, 6, 19, true, "US"),
                H("Independence Day", year, 7, 4, true, "US"),
                H("Labor Day", NthWeekday(year, 9, DayOfWeek.Monday, 1), false, "US"),
                H("Thanksgiving Day", NthWeekday(year, 11, DayOfWeek.Thursday, 4), false, "US"),
                H("Christmas Day", year, 12, 25, true, "US"),
            },
            "UK" => new List<PublicHoliday>
            {
                H("New Year's Day", year, 1, 1, true, "UK"),
                H("Good Friday", EasterSunday(year).AddDays(-2), false, "UK"),
                H("Easter Monday", EasterSunday(year).AddDays(1), false, "UK"),
                H("Early May Bank Holiday", NthWeekday(year, 5, DayOfWeek.Monday, 1), false, "UK"),
                H("Spring Bank Holiday", LastWeekday(year, 5, DayOfWeek.Monday), false, "UK"),
                H("Summer Bank Holiday", LastWeekday(year, 8, DayOfWeek.Monday), false, "UK"),
                H("Christmas Day", year, 12, 25, true, "UK"),
                H("Boxing Day", year, 12, 26, true, "UK"),
            },
            _ => new List<PublicHoliday>
            {
                H("New Year's Day", year, 1, 1, true, "INTL"),
                H("International Workers' Day", year, 5, 1, true, "INTL"),
                H("Christmas Day", year, 12, 25, true, "INTL"),
            }
        };
    }

    private static PublicHoliday H(string name, int y, int m, int d, bool recurring, string code) =>
        new() { Name = name, Date = new DateOnly(y, m, d), IsRecurringAnnually = recurring, CountryPreset = code };

    private static PublicHoliday H(string name, DateOnly date, bool recurring, string code) =>
        new() { Name = name, Date = date, IsRecurringAnnually = recurring, CountryPreset = code };

    private static DateOnly NthWeekday(int year, int month, DayOfWeek day, int n)
    {
        var d = new DateOnly(year, month, 1);
        var offset = ((int)day - (int)d.DayOfWeek + 7) % 7;
        return d.AddDays(offset + (n - 1) * 7);
    }

    private static DateOnly LastWeekday(int year, int month, DayOfWeek day)
    {
        var d = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var offset = ((int)d.DayOfWeek - (int)day + 7) % 7;
        return d.AddDays(-offset);
    }

    // Anonymous Gregorian algorithm
    private static DateOnly EasterSunday(int year)
    {
        int a = year % 19;
        int b = year / 100;
        int c = year % 100;
        int d = b / 4;
        int e = b % 4;
        int f = (b + 8) / 25;
        int g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4;
        int k = c % 4;
        int l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31;
        int day = ((h + l - 7 * m + 114) % 31) + 1;
        return new DateOnly(year, month, day);
    }
}

public static class CsvHelper
{
    public static string Escape(object? value)
    {
        var s = value?.ToString() ?? string.Empty;
        if (s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r'))
            return $"\"{s.Replace("\"", "\"\"")}\"";
        return s;
    }

    public static string ToCsv(IEnumerable<string> headers, IEnumerable<IEnumerable<object?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Escape)));
        foreach (var row in rows)
            sb.AppendLine(string.Join(",", row.Select(Escape)));
        return sb.ToString();
    }

    public static List<string[]> ParseCsvLines(string content)
    {
        var result = new List<string[]>();
        using var reader = new StringReader(content);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var cols = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                    else if (ch == '"') inQuotes = false;
                    else current.Append(ch);
                }
                else
                {
                    if (ch == '"') inQuotes = true;
                    else if (ch == ',') { cols.Add(current.ToString().Trim()); current.Clear(); }
                    else current.Append(ch);
                }
            }
            cols.Add(current.ToString().Trim());
            result.Add(cols.ToArray());
        }
        return result;
    }
}

public static class IcsExporter
{
    public static string BuildCalendar(string calName, IEnumerable<(string Uid, string Summary, string Description, DateOnly Start, DateOnly End, string Status)> events)
    {
        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCALENDAR");
        sb.AppendLine("VERSION:2.0");
        sb.AppendLine("PRODID:-//LeaveFlow//Annual Leave Management//EN");
        sb.AppendLine($"X-WR-CALNAME:{EscapeIcs(calName)}");
        var stamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ");
        foreach (var ev in events)
        {
            sb.AppendLine("BEGIN:VEVENT");
            sb.AppendLine($"UID:{ev.Uid}@leaveflow.local");
            sb.AppendLine($"DTSTAMP:{stamp}");
            sb.AppendLine($"DTSTART;VALUE=DATE:{ev.Start:yyyyMMdd}");
            sb.AppendLine($"DTEND;VALUE=DATE:{ev.End.AddDays(1):yyyyMMdd}");
            sb.AppendLine($"SUMMARY:{EscapeIcs(ev.Summary)}");
            sb.AppendLine($"DESCRIPTION:{EscapeIcs(ev.Description)}");
            sb.AppendLine($"STATUS:{ev.Status}");
            sb.AppendLine("END:VEVENT");
        }
        sb.AppendLine("END:VCALENDAR");
        return sb.ToString();
    }

    private static string EscapeIcs(string s) =>
        (s ?? "").Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");
}
