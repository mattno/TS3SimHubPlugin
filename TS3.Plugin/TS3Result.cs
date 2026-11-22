using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    internal enum TS3ValueType
    {
        Int,
        String,
        Bool
    }

    internal sealed class TS3ResultRow
    {
        public TS3ResultRow(Dictionary<string, object> values, Dictionary<string, string> rawValues)
        {
            Values = values;
            RawValues = rawValues;
        }

        public Dictionary<string, object> Values { get; }
        public Dictionary<string, string> RawValues { get; }
    }

    public abstract class TS3Result
    {
        public virtual bool Success => true;

        /// <summary>
        /// Contains only response lines with actual payload data (error line stripped).
        /// </summary>
        protected readonly List<string> _data = new List<string>();


        public void AddResultLine(string resultLine)
        {
            _data.Add(resultLine);
        }

        public bool TryGetString(string key, out string value, string defaultValue = null)
        {
            value = defaultValue;
            foreach (var line in _data)
            {
                var kv = ParseKeyValuePairs(line);
                if (kv.TryGetValue(key, out var strValue))
                {
                    value = strValue;
                    return true;
                }
            }
            return false;
        }

        public bool TryGetInt(string key, out int value, int defaultValue = 0)
        {
            value = defaultValue;
            foreach (var line in _data)
            {
                var kv = ParseKeyValuePairs(line);
                if (kv.TryGetInt(key, out value))
                {
                    return true;
                }
            }
            return false;
        }
        public bool TryGetBool(string key, out bool value, bool defaultValue = false)
        {
            value = defaultValue;
            foreach (var line in _data)
            {
                var kv = ParseKeyValuePairs(line);
                if (kv.TryGetInt(key, out var  intAsBool))
                {
                    value = intAsBool == 1;
                    return true;
                }
            }
            return false;
        }

        internal List<TS3ResultRow> CollectAll(params (string Name, TS3ValueType Type)[] items)
        {
            if (items == null || items.Length == 0)
            {
                throw new ArgumentException("At least one field is required.", nameof(items));
            }

            if (items.Any(item => string.IsNullOrWhiteSpace(item.Name)))
            {
                throw new ArgumentException("Field names cannot be empty.", nameof(items));
            }

            if (items.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            {
                throw new ArgumentException("Field names must be unique.", nameof(items));
            }

            var list = new List<TS3ResultRow>();
            foreach (var line in _data)
            {
                var entries = line.Split('|');
                foreach (var entry in entries)
                {
                    var rawValues = ParseKeyValuePairs(entry);
                    var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    var matches = true;

                    foreach (var item in items)
                    {
                        if (!rawValues.TryGetString(item.Name, out var rawValue))
                        {
                            matches = false;
                            break;
                        }

                        if (item.Type == TS3ValueType.String)
                        {
                            values[item.Name] = rawValue;
                        }
                        else if (item.Type == TS3ValueType.Int)
                        {
                            if (!int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intValue))
                            {
                                matches = false;
                                break;
                            }
                            values[item.Name] = intValue;
                        }
                        else if (item.Type == TS3ValueType.Bool)
                        {
                            if (!int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intValue))
                            {
                                matches = false;
                                break;
                            }
                            values[item.Name] = intValue == 1;
                        }
                        else
                        {
                            throw new ArgumentOutOfRangeException(nameof(items), item.Type, "Unsupported TeamSpeak value type.");
                        }
                    }

                    if (matches)
                    {
                        list.Add(new TS3ResultRow(values, rawValues));
                    }
                }
            }
            return list;
        }

        protected Dictionary<string, string> ParseKeyValuePairs(string raw)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var parts = raw.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var part in parts)
            {
                var split = part.Split(new[] { '=' }, 2);
                string key = split[0];
                string val = split.Length == 2 ? Unescape(split[1]) : string.Empty;

                dict[key] = val;
            }

            return dict;
        }

        public static string Unescape(string input)
        {
            if (string.IsNullOrEmpty(input) || input.IndexOf('\\') < 0) return input;

            return input
                .Replace(@"\s", " ")
                .Replace(@"\/", "/")
                .Replace(@"\p", "|")
                .Replace(@"\a", "\a")
                .Replace(@"\b", "\b")
                .Replace(@"\f", "\f")
                .Replace(@"\n", "\n")
                .Replace(@"\r", "\r")
                .Replace(@"\t", "\t")
                .Replace(@"\v", "\v")
                .Replace(@"\\", @"\");
        }

    }



    public class TS3CommandResult : TS3Result {

        public string Command { get; set; }
        public int ErrorId { get; private set; }
        public string ErrorMsg { get; private set; } = string.Empty;
        public override bool Success => ErrorId == 0;

        public void EnsureSuccess()
        {
            if (!Success)
            {
                throw new TS3CommandException(Command, ErrorId, ErrorMsg);
            }
        }

        internal void Done(string resultLine)
        {
            AddResultLine(resultLine);
            var kv = ParseKeyValuePairs(resultLine);
            if (kv.TryGetInt("id", out var id))
                ErrorId = id;

            if (kv.TryGetValue("msg", out var msg))
                ErrorMsg = msg;
        }
    }


    public class TS3Command
    {
        public string Command { get; set; }
        public string StopLine { get; set; }

        private readonly TS3CommandResult _result = new TS3CommandResult();

        internal void AddResultLine(string line)
        {
            _result.AddResultLine(line);
        }

        internal TS3CommandResult Done(string resultLine)
        {
            _result.Command = Command;
            _result.Done(resultLine);
            return _result;
        }

    }

    public class TS3CommandException : Exception
    {
        public string Command { get; }
        public int ErrorId { get; }
        public string ErrorMsg { get; }

        public TS3CommandException(string command, int errorId, string errorMsg)
            : base($"TS3 command '{command}' failed with error {errorId}: {errorMsg}")
        {
            Command = command;
            ErrorId = errorId;
            ErrorMsg = errorMsg;
        }
    }



    public class TS3NotificationResult : TS3Result
    {
        public TS3NotificationResult(string rawline)
        {
            var firstSpace = rawline.IndexOf(' ');
            Notification = firstSpace > 0 ? rawline.Substring(0, firstSpace) : rawline;

            AddResultLine(rawline);
        }

        public string Notification { get; private set; }
    }


}
