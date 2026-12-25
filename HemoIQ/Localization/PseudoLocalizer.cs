using System.Text;

namespace HemoIQ.Localization
{
    /// <summary>
    /// Pseudo-localization (#40): "[Ŝåvé ~~]" for "Save". Brackets show where a string is cut off, the
    /// accents show text that bypassed the resources, and the padding (about 30 %, as German or French
    /// often need) shows layouts that cannot grow. Access-key underscores and {0} placeholders are kept.
    /// </summary>
    public static class PseudoLocalizer
    {
        private const string Plain = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
        private const string Accented = "åƀçđéƒĝĥíĵķļɱñöþǫŕšţüṽŵẋýžÅƁÇĐÉƑĜĤÍĴĶĻṀÑÖÞǪŔŠŢÜṼŴẊÝŽ";

        public static string Transform(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new StringBuilder(text.Length * 2);
            sb.Append('[');
            var depth = 0;
            var letters = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '{') depth++;
                if (depth == 0 && c != '_' && (i == 0 || text[i - 1] != '_'))
                {
                    var index = Plain.IndexOf(c, System.StringComparison.Ordinal);
                    if (index >= 0) { sb.Append(Accented[index]); letters++; continue; }
                }
                if (c == '}' && depth > 0) depth--;
                sb.Append(c);
            }
            sb.Append(' ').Append('~', System.Math.Max(2, letters * 3 / 10)).Append(']');
            return sb.ToString();
        }
    }
}
