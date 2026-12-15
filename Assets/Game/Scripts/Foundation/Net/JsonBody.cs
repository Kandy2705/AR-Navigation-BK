using System.Globalization;
using System.Text;

namespace Game.Foundation.Net
{
    /// <summary>
    /// Writes one flat JSON object for a request body. JsonUtility cannot leave a field out or send null (it writes
    /// "" and 0), but the backend treats optional fields as absent; a field whose value is null is simply not written.
    /// </summary>
    public sealed class JsonBody
    {
        private readonly StringBuilder builder = new StringBuilder("{");
        private bool empty = true;

        /// <summary>Writes a string; null leaves the field out, <paramref name="maxLength"/> cuts longer text.</summary>
        public JsonBody Add(string name, string value, int maxLength = 0)
        {
            if (value == null)
            {
                return this;
            }

            value = Truncate(value, maxLength);
            Name(name);
            builder.Append('"').Append(Escape(value)).Append('"');
            return this;
        }

        public JsonBody Add(string name, int value)
        {
            Name(name);
            builder.Append(value.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        /// <summary>Writes a number with at most three decimals; null, NaN and infinity leave the field out.</summary>
        public JsonBody Add(string name, double? value)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            {
                return this;
            }

            Name(name);
            builder.Append(value.Value.ToString("0.###", CultureInfo.InvariantCulture));
            return this;
        }

        public JsonBody Add(string name, bool value)
        {
            Name(name);
            builder.Append(value ? "true" : "false");
            return this;
        }

        public override string ToString()
        {
            return builder.ToString() + "}";
        }

        /// <summary>The first <paramref name="maxLength"/> characters (all of them when it is 0), never splitting an emoji.</summary>
        public static string Truncate(string value, int maxLength)
        {
            if (value == null || maxLength <= 0 || value.Length <= maxLength)
            {
                return value;
            }

            int length = char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
            return value.Substring(0, length);
        }

        public static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var escaped = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': escaped.Append("\\\""); break;
                    case '\\': escaped.Append("\\\\"); break;
                    case '\n': escaped.Append("\\n"); break;
                    case '\r': escaped.Append("\\r"); break;
                    case '\t': escaped.Append("\\t"); break;
                    case '\b': escaped.Append("\\b"); break;
                    case '\f': escaped.Append("\\f"); break;
                    default:
                        if (c < ' ')
                        {
                            escaped.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            escaped.Append(c);
                        }

                        break;
                }
            }

            return escaped.ToString();
        }

        private void Name(string name)
        {
            if (!empty)
            {
                builder.Append(',');
            }

            empty = false;
            builder.Append('"').Append(Escape(name)).Append("\":");
        }
    }
}
