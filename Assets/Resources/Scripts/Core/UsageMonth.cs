using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AmblyoBye.Core
{
    // One month of UsageLog and its CSV format: a "day,seconds" header, then one row per day that has an entry.
    internal sealed class UsageMonth
    {
        private const int MaxDay = 31;

        private readonly int[] _seconds = new int[MaxDay + 1];
        private readonly bool[] _hasRow = new bool[MaxDay + 1];

        public UsageMonth(int year, int month)
        {
            Year = year;
            Month = month;
        }

        public int Year { get; }

        public int Month { get; }

        // False until the rows on disk, if any, are included.
        public bool IsLoaded { get; private set; }

        public int FailedLoads { get; set; }

        public bool HasRows { get; private set; }

        public DebouncedSaver Saver { get; set; }

        public int GetSeconds(int day)
        {
            return day >= 1 && day <= MaxDay ? _seconds[day] : 0;
        }

        public void AddSeconds(int day, int seconds)
        {
            _seconds[day] = (int)Math.Min((long)_seconds[day] + seconds, int.MaxValue);
            _hasRow[day] = true;
            HasRows = true;
        }

        // As tolerant as the parser of app versions up to 1.4: every character that is not a letter, a digit or a
        // separator is ignored (BOM, blanks, quotes, signs), ';' works like ',', unusable rows are skipped, and the
        // last row of a day wins.
        public void AddStoredRows(string csv)
        {
            var storedSeconds = new int[MaxDay + 1];
            var isStored = new bool[MaxDay + 1];
            var row = new StringBuilder(32);
            bool isFirstRow = true;

            using (var reader = new StringReader(csv))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    row.Clear();
                    foreach (char character in line)
                    {
                        if (IsSignificant(character))
                        {
                            row.Append(character);
                        }
                    }

                    string text = row.ToString();
                    bool isHeader = isFirstRow && IsHeader(text);
                    isFirstRow = false;

                    if (!isHeader && TryParseRow(text, out int day, out int seconds))
                    {
                        storedSeconds[day] = seconds;
                        isStored[day] = true;
                    }
                }
            }

            for (int day = 1; day <= MaxDay; day++)
            {
                if (isStored[day])
                {
                    AddSeconds(day, storedSeconds[day]);
                }
            }

            IsLoaded = true;
        }

        public string ToCsv(string header)
        {
            var csv = new StringBuilder(512);
            csv.Append(header);
            for (int day = 1; day <= MaxDay; day++)
            {
                if (_hasRow[day])
                {
                    csv.Append(day).Append(',').Append(_seconds[day]).Append('\n');
                }
            }

            return csv.ToString();
        }

        private static bool IsSignificant(char character)
        {
            return (character >= 'a' && character <= 'z')
                || (character >= 'A' && character <= 'Z')
                || (character >= '0' && character <= '9')
                || character == ','
                || character == ';';
        }

        private static bool IsHeader(string text)
        {
            return text.Equals("day,seconds", StringComparison.OrdinalIgnoreCase)
                || text.Equals("day;seconds", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryParseRow(string text, out int day, out int seconds)
        {
            seconds = 0;
            day = 0;

            string[] cells = text.Split(text.IndexOf(',') >= 0 ? ',' : ';');
            return cells.Length >= 2
                && int.TryParse(cells[0], NumberStyles.None, CultureInfo.InvariantCulture, out day)
                && int.TryParse(cells[1], NumberStyles.None, CultureInfo.InvariantCulture, out seconds)
                && day >= 1
                && day <= MaxDay;
        }
    }
}
