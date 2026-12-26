using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.Movies
{
    public class MovieTitleMatch
    {
        public static readonly MovieTitleMatch None = new MovieTitleMatch();

        /// <summary>The name holds this title and nothing that says it is another movie.</summary>
        public bool IsExact { get; set; }

        // Release year in the name
        public int? Year { get; set; }
        public bool NamesStudio { get; set; }

        // One word titles ("Pirates") need something more than the title
        public bool IsSingleWord { get; set; }

        // "Title - Performer" can be the whole movie, or only her scene of it
        public bool NamesPerformer { get; set; }
    }

    /// <summary>
    /// A name or a movie, taken apart once so it can be compared with thousands of others.
    /// </summary>
    public sealed class MovieWords
    {
        internal List<MovieTitleMatcher.Token> Tokens { get; init; }
        internal string Joined { get; init; }
        internal List<string> Numbers { get; init; }

        // Only for a movie
        internal MovieWords Studio { get; init; }
        internal HashSet<string> PerformerWords { get; init; }

        internal HashSet<string> Words => field ??= Tokens.Select(t => t.Text).ToHashSet();
    }

    /// <summary>
    /// Compares file and release names with movie titles. Volume and part numbers count: "Foo 2" is not "Foo".
    /// Anything in the name that can't be explained (another number, extra words, "cd1") makes it not exact.
    /// </summary>
    public static class MovieTitleMatcher
    {
        private const double MinimumTitleOverlap = 0.6;
        private const double MinimumNameOverlap = 0.4;

        private static readonly Regex Apostrophe = new Regex(@"['\u0060\u00B4\u2018\u2019]", RegexOptions.Compiled);
        private static readonly Regex FullDate = new Regex(@"\b((?:19|20)[0-9]{2})[-._ ](?:0[1-9]|1[0-2])[-._ ](?:0[1-9]|[12][0-9]|3[01])\b", RegexOptions.Compiled);
        private static readonly Regex Separator = new Regex(@"[^\p{L}\p{Nd}]+", RegexOptions.Compiled);
        private static readonly Regex YearToken = new Regex(@"^(?:19[3-9][0-9]|20[0-4][0-9])$", RegexOptions.Compiled);
        private static readonly Regex Number = new Regex(@"^[0-9]{1,3}$", RegexOptions.Compiled);
        private static readonly Regex JoinedVolume = new Regex(@"^(?:vol|volume|part|pt|episode|chapter)([0-9]{1,3})$", RegexOptions.Compiled);
        private static readonly Regex TechnicalToken = new Regex(@"^(?:[0-9]{3,4}[pi]|[0-9]{3,4}x[0-9]{3,4}|[248]k|uhd|fhd|hd|sd|hdr[0-9]*|sdr|[0-9]{1,2}bit|[0-9]{2}fps|dvd|dvd[59r]|dvdrip|dvdscr|hddvd|bdrip|brrip|bdremux|remux|bluray|web|webrip|webdl|hdrip|hdtv|tvrip|vodrip|vhsrip|camrip|[xh]26[45]|hevc|avc|av1|vp9|xvid|divx|mpeg[0-9]?|mp4|mkv|avi|wmv|m4v|aac[0-9]*|ac3|eac3|ddp?[0-9]*|dts|mp3|flac|repack|rerip|proper|nzb|torrent)$", RegexOptions.Compiled);

        private static readonly HashSet<string> VolumeWords = new HashSet<string> { "vol", "volume", "part", "pt", "episode", "chapter", "no", "nr" };
        private static readonly HashSet<string> Articles = new HashSet<string> { "the", "a", "an" };

        // Says nothing about which movie it is, but what comes after it can still matter
        private static readonly HashSet<string> IgnoredWords = new HashSet<string>
        {
            "xxx", "the", "movie", "film", "full", "complete", "uncut", "unrated", "uncensored", "remastered", "restored", "internal", "retail", "limited",
            "multi", "english", "german", "french", "spanish", "italian", "dutch", "subbed", "dubbed", "porn", "adult"
        };

        private static readonly Dictionary<string, string> RomanNumerals = new Dictionary<string, string>
        {
            { "ii", "2" }, { "iii", "3" }, { "iv", "4" }, { "vi", "6" }, { "vii", "7" }, { "viii", "8" }, { "ix", "9" }, { "xi", "11" }, { "xii", "12" },
            { "xiii", "13" }, { "xiv", "14" }, { "xv", "15" }, { "xvi", "16" }, { "xvii", "17" }, { "xviii", "18" }, { "xix", "19" }, { "xx", "20" }
        };

        // Only a number right after "vol", "part" and so on, otherwise "I" and "X" are words
        private static readonly Dictionary<string, string> SingleLetterNumerals = new Dictionary<string, string> { { "i", "1" }, { "v", "5" }, { "x", "10" } };

        internal sealed class Token
        {
            public Token(string text, bool isVolume = false)
            {
                Text = text;
                IsVolume = isVolume;
                IsYear = YearToken.IsMatch(text);
                IsNumber = Number.IsMatch(text);
            }

            public string Text { get; }
            public bool IsVolume { get; }
            public bool IsYear { get; }
            public bool IsNumber { get; }
        }

        public static MovieWords PrepareName(string name)
        {
            return ToWords(Tokenize(name));
        }

        public static MovieWords PrepareMovie(string title, string studio = null, IEnumerable<string> performers = null)
        {
            return ToWords(TokenizeTitle(title),
                           ToWords(Tokenize(MovieExtensions.CleanStudioName(studio))),
                           (performers ?? Enumerable.Empty<string>()).SelectMany(p => Tokenize(p).Select(t => t.Text)).ToHashSet());
        }

        public static MovieTitleMatch Match(string name, string title, string studio = null, IEnumerable<string> performers = null)
        {
            return Match(PrepareName(name), PrepareMovie(title, studio, performers));
        }

        public static MovieTitleMatch Match(MovieWords name, MovieWords movie)
        {
            var tokens = name.Tokens;

            if (!tokens.Any() || !movie.Tokens.Any())
            {
                return MovieTitleMatch.None;
            }

            var namesStudio = false;
            int? year = null;
            var position = 0;

            // Studio, year or noise can come before the title
            while (position < tokens.Count)
            {
                foreach (var length in TitleLengthsAt(tokens, position, movie))
                {
                    var match = ReadRest(tokens, position + length, movie);

                    if (match != null)
                    {
                        match.IsExact = true;
                        match.Year ??= year;
                        match.NamesStudio |= namesStudio;
                        match.IsSingleWord = movie.Tokens.Count == 1;

                        return match;
                    }
                }

                var studioLength = StudioLengthAt(tokens, position, movie.Studio);

                if (studioLength > 0)
                {
                    namesStudio = true;
                    position += studioLength;
                }
                else if (tokens[position].IsYear)
                {
                    year = int.Parse(tokens[position].Text);
                    position++;
                }
                else if (Articles.Contains(tokens[position].Text) || IgnoredWords.Contains(tokens[position].Text))
                {
                    position++;
                }
                else
                {
                    break;
                }
            }

            return MovieTitleMatch.None;
        }

        /// <summary>
        /// 0 to 1: how much a name looks like a title. 0 as soon as the numbers differ.
        /// </summary>
        public static double Similarity(string name, string title, string studio = null)
        {
            return Similarity(PrepareName(name), PrepareMovie(title, studio));
        }

        public static double Similarity(MovieWords name, MovieWords movie)
        {
            var titleWords = movie.Words;

            // Cheap check first, most movies have nothing in common with the name
            if (!titleWords.Any() || titleWords.Count(name.Words.Contains) < titleWords.Count * MinimumTitleOverlap)
            {
                return 0;
            }

            var nameTokens = TitlePart(name.Tokens).Where(t => titleWords.Contains(t.Text) || (!movie.Studio.Words.Contains(t.Text) && !IgnoredWords.Contains(t.Text))).ToList();

            if (!nameTokens.Any() || !movie.Numbers.SequenceEqual(Numbers(nameTokens)))
            {
                return 0;
            }

            var words = nameTokens.Select(t => t.Text).ToHashSet();
            var shared = words.Count(titleWords.Contains);
            var ofTitle = (double)shared / titleWords.Count;
            var ofName = (double)shared / words.Count;

            return ofTitle >= MinimumTitleOverlap && ofName >= MinimumNameOverlap ? (ofTitle + ofName) / 2 : 0;
        }

        /// <summary>The part of a name that most likely is the title, to search with.</summary>
        public static string GetSearchTitle(string name)
        {
            return string.Join(" ", TitlePart(Tokenize(name)).Where(t => t.Text != "xxx").Select(t => t.Text));
        }

        public static int? GetYear(string name)
        {
            // The first token can be a title that is a number ("2001 ...")
            var year = Tokenize(name).Skip(1).LastOrDefault(t => t.IsYear);

            return year == null ? null : int.Parse(year.Text);
        }

        private static MovieTitleMatch ReadRest(List<Token> tokens, int position, MovieWords movie)
        {
            var match = new MovieTitleMatch();
            var technical = false;

            while (position < tokens.Count)
            {
                var token = tokens[position];

                if (token.IsYear)
                {
                    match.Year ??= int.Parse(token.Text);
                    position++;
                    continue;
                }

                if (technical)
                {
                    // Codec, audio and release group. A part number after them still says which part it is.
                    if (token.IsVolume)
                    {
                        return null;
                    }

                    position++;
                    continue;
                }

                var studioLength = StudioLengthAt(tokens, position, movie.Studio);

                if (studioLength > 0)
                {
                    match.NamesStudio = true;
                    position += studioLength;
                }
                else if (IsTechnical(tokens, position))
                {
                    technical = true;
                    position++;
                }
                else if (!token.IsNumber && IgnoredWords.Contains(token.Text))
                {
                    position++;
                }
                else if (!token.IsNumber && movie.PerformerWords.Contains(token.Text))
                {
                    match.NamesPerformer = true;
                    position++;
                }
                else
                {
                    return null;
                }
            }

            return match;
        }

        // How many tokens the title takes at this position, nothing when it isn't there
        private static IEnumerable<int> TitleLengthsAt(List<Token> tokens, int position, MovieWords title)
        {
            // Nearly every comparison ends here
            if (!title.Joined.StartsWith(tokens[position].Text, StringComparison.Ordinal))
            {
                yield break;
            }

            if (HasTokensAt(tokens, position, title.Tokens))
            {
                yield return title.Tokens.Count;
            }

            // "BlowJob" and "Blow Job", as long as the numbers are the same
            var joined = string.Empty;

            for (var length = 1; position + length <= tokens.Count && joined.Length < title.Joined.Length; length++)
            {
                joined += tokens[position + length - 1].Text;

                if (length != title.Tokens.Count && joined == title.Joined && title.Numbers.SequenceEqual(Numbers(tokens.Skip(position).Take(length))))
                {
                    yield return length;
                }
            }
        }

        private static int StudioLengthAt(List<Token> tokens, int position, MovieWords studio)
        {
            if (!studio.Tokens.Any())
            {
                return 0;
            }

            if (HasTokensAt(tokens, position, studio.Tokens))
            {
                return studio.Tokens.Count;
            }

            // "DigitalPlayground"
            return tokens[position].Text == studio.Joined ? 1 : 0;
        }

        private static bool HasTokensAt(List<Token> tokens, int position, List<Token> wanted)
        {
            if (position + wanted.Count > tokens.Count)
            {
                return false;
            }

            for (var i = 0; i < wanted.Count; i++)
            {
                if (tokens[position + i].Text != wanted[i].Text)
                {
                    return false;
                }
            }

            return true;
        }

        private static MovieWords ToWords(List<Token> tokens, MovieWords studio = null, HashSet<string> performerWords = null)
        {
            return new MovieWords
            {
                Tokens = tokens,
                Joined = string.Concat(tokens.Select(t => t.Text)),
                Numbers = Numbers(tokens),
                Studio = studio,
                PerformerWords = performerWords
            };
        }

        private static List<Token> TitlePart(List<Token> tokens)
        {
            var result = new List<Token>();

            for (var i = 0; i < tokens.Count; i++)
            {
                if (result.Any() && (tokens[i].IsYear || IsTechnical(tokens, i)))
                {
                    break;
                }

                result.Add(tokens[i]);
            }

            return result;
        }

        private static List<string> Numbers(IEnumerable<Token> tokens)
        {
            return tokens.Where(t => t.IsNumber).Select(t => t.Text).ToList();
        }

        private static bool IsTechnical(List<Token> tokens, int position)
        {
            var text = tokens[position].Text;
            var next = position + 1 < tokens.Count ? tokens[position + 1].Text : null;

            return TechnicalToken.IsMatch(text) ||
                   (text is "h" or "x" && next is "264" or "265") ||
                   (text == "blu" && next == "ray");
        }

        private static List<Token> TokenizeTitle(string title)
        {
            var tokens = Tokenize(title);

            // "The Foo" and "Foo, The"
            while (tokens.Count > 1 && Articles.Contains(tokens[0].Text))
            {
                tokens.RemoveAt(0);
            }

            while (tokens.Count > 1 && tokens[^1].Text == "the")
            {
                tokens.RemoveAt(tokens.Count - 1);
            }

            return tokens;
        }

        private static List<Token> Tokenize(string value)
        {
            var tokens = new List<Token>();

            if (value.IsNullOrWhiteSpace())
            {
                return tokens;
            }

            value = Apostrophe.Replace(value, string.Empty).Replace("&", " and ").RemoveDiacritics().ToLowerInvariant();
            value = FullDate.Replace(value, "$1");

            var words = Separator.Split(value).Where(w => w.Length > 0).ToList();

            for (var i = 0; i < words.Count; i++)
            {
                var word = words[i];
                var joinedVolume = JoinedVolume.Match(word);

                if (i > 0 && joinedVolume.Success)
                {
                    tokens.Add(new Token(TrimZeros(joinedVolume.Groups[1].Value), true));
                    continue;
                }

                if (i > 0 && i + 1 < words.Count && VolumeWords.Contains(word) && ToVolumeNumber(words[i + 1]) is { } volume)
                {
                    tokens.Add(new Token(volume, true));
                    i++;
                    continue;
                }

                if (i > 0 && RomanNumerals.TryGetValue(word, out var number))
                {
                    tokens.Add(new Token(number));
                    continue;
                }

                tokens.Add(new Token(Number.IsMatch(word) ? TrimZeros(word) : word));
            }

            return tokens;
        }

        private static string ToVolumeNumber(string word)
        {
            if (Number.IsMatch(word))
            {
                return TrimZeros(word);
            }

            return RomanNumerals.GetValueOrDefault(word) ?? SingleLetterNumerals.GetValueOrDefault(word);
        }

        private static string TrimZeros(string number)
        {
            var trimmed = number.TrimStart('0');

            return trimmed.Length == 0 ? "0" : trimmed;
        }
    }
}
