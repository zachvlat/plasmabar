namespace PlasmaBar.Launcher;

/// <summary>Ranks app names against what the user typed. Higher is better; 0 is no match.</summary>
public static class AppSearch
{
    public static int Score(string name, string query)
    {
        query = query.Trim();
        if (query.Length == 0)
        {
            return 0;
        }

        int index = name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
        if (index == 0)
        {
            return name.Length == query.Length ? 1000 : 900 - Math.Min(name.Length, 99);
        }

        for (int i = index; i > 0; i = name.IndexOf(query, i + 1, StringComparison.CurrentCultureIgnoreCase))
        {
            if (!char.IsLetterOrDigit(name[i - 1]))
            {
                return 700 - Math.Min(name.Length, 99);
            }
        }

        if (index > 0)
        {
            return 500 - Math.Min(name.Length, 99);
        }

        // Letters in order, such as "vsc" for "Visual Studio Code". It has to start
        // at the start of a word, or short queries would match almost everything.
        int best = 0;
        for (int start = 0; start < name.Length; start++)
        {
            if (start == 0 || !char.IsLetterOrDigit(name[start - 1]))
            {
                best = Math.Max(best, SubsequenceScore(name, query, start));
            }
        }

        return best;
    }

    private static int SubsequenceScore(string name, string query, int start)
    {
        int matched = 0;
        int gaps = 0;

        for (int i = start; i < name.Length && matched < query.Length; i++)
        {
            if (char.ToUpperInvariant(name[i]) == char.ToUpperInvariant(query[matched]))
            {
                matched++;
            }
            else if (matched == 0)
            {
                return 0;
            }
            else
            {
                gaps++;
            }
        }

        return matched == query.Length ? Math.Max(1, 300 - gaps * 5) : 0;
    }
}
