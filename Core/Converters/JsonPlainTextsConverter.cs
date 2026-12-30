using System;
using System.Linq;
using System.Text.RegularExpressions;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CKAN
{
    /// <summary>CWAN fork: optional texts by other authors. Whatever isn't usable is left out, never an error.</summary>
    public class JsonPlainTextsConverter : JsonConverter
    {
        public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            var token = JToken.Load(reader);
            var texts = (token is JArray array ? array.AsEnumerable() : new JToken[] { token })
                        .Where(t => t.Type == JTokenType.String)
                        .Select(t => unwanted.Replace((string)t!, " ").Trim())
                        .Where(s => s.Length > 0)
                        .Select(s => s.Length > MaxLength ? s.Substring(0, MaxLength).TrimEnd() + "..." : s)
                        .Take(MaxTexts)
                        .ToList();
            return texts.Count > 0 ? texts : null;
        }

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
            => serializer.Serialize(writer, value);

        public override bool CanConvert(Type objectType) => false;

        private const int MaxTexts = 15, MaxLength = 300;
        // Line breaks, control characters and the ones that turn the writing direction around
        private static readonly Regex unwanted = new Regex(@"[\s\p{Cc}\p{Cf}]+", RegexOptions.Compiled);
    }
}
