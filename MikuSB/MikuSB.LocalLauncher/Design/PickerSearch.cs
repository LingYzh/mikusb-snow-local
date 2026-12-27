namespace MikuSB.LocalLauncher.Design;

// Compile the search once. A qualified ID or a full template must match that field exactly.
internal sealed class PickerSearch(string input)
{
    private enum Field { Text, Identity, Template }
    private readonly (Field Target, string Word)[] words =
        input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Parse).ToArray();

    private static (Field, string) Parse(string word)
    {
        if (word[0] is '@' or '#' or '＠' or '＃' && word.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0)
            return (Field.Identity, word.Replace('＠', '@').Replace('＃', '#'));

        if (word.IndexOfAny(['-', '/', ',', '，', '／']) >= 0)
        {
            var fields = word.Split(['-', '/', '／', ',', '，']);
            if (fields.Length == 4 && fields.All(s => s.Length != 0 && s.All(char.IsAsciiDigit)))
                return (Field.Template, string.Join('/', fields));
        }
        return (Field.Text, word);
    }

    public bool Matches(PickerItem row, string extra = "")
    {
        foreach (var (target, word) in words)
        {
            var matches = target switch
            {
                Field.Identity => word == row.Identity,
                Field.Template => word == row.Template,
                _ => row.Title.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                     row.Detail.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                     row.Badge.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                     extra.Contains(word, StringComparison.OrdinalIgnoreCase)
            };
            if (!matches) return false;
        }
        return true;
    }
}
