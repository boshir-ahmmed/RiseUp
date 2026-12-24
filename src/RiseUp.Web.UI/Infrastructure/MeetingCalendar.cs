using System.Globalization;
using System.Text;

namespace RiseUp.Web.UI.Infrastructure;

internal static class MeetingCalendar
{
    public static byte[] Create(int id, DateTime start, string title, string agenda)
    {
        static string Stamp(DateTime utc) => utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        static string Escape(string text) => text.ReplaceLineEndings("\n").Replace("\\", "\\\\")
            .Replace(";", "\\;").Replace(",", "\\,").Replace("\n", "\\n");

        if (string.IsNullOrEmpty(agenda)) agenda = "Video call link: agree in your RiseUp conversation.";
        string[] lines = [
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//RiseUp//Meetings//EN", "BEGIN:VEVENT",
            $"UID:riseup-meeting-{id}@riseup", $"DTSTAMP:{Stamp(DateTime.UtcNow)}",
            $"DTSTART:{Stamp(start)}", $"DTEND:{Stamp(start.AddMinutes(45))}",
            $"SUMMARY:{Escape(title)}", $"DESCRIPTION:{Escape(agenda)}", "END:VEVENT", "END:VCALENDAR"
        ];
        // RFC 5545 folds at 75 octets, including the continuation space. Keep UTF-8 characters intact.
        var calendar = new StringBuilder();
        foreach (var line in lines)
        {
            var bytes = 0;
            foreach (var rune in line.EnumerateRunes())
            {
                if (bytes + rune.Utf8SequenceLength > 75)
                {
                    calendar.Append("\r\n ");
                    bytes = 1;
                }
                calendar.Append(rune.ToString());
                bytes += rune.Utf8SequenceLength;
            }
            calendar.Append("\r\n");
        }
        return Encoding.UTF8.GetBytes(calendar.ToString());
    }
}
