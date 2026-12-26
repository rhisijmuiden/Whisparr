using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Movies;

namespace NzbDrone.Core.Test.Movies
{
    [TestFixture]
    public class MovieTitleMatcherFixture
    {
        [Test]
        public void should_not_fail_on_digits_of_another_script()
        {
            MovieTitleMatcher.GetYear("Foo Bar 201\u0664").Should().BeNull();
        }

        [TestCase("Foo Bar", "Foo Bar")]
        [TestCase("foo.bar", "Foo Bar")]
        [TestCase("Foo_Bar-1080p", "Foo Bar")]
        [TestCase("Foo.Bar.2011.XXX.1080p.WEB-DL.H264-GRP", "Foo Bar")]
        [TestCase("Foo.Bar.XXX.2011.DVDRip.XviD-GRP", "Foo Bar")]
        [TestCase("Foo Bar (2011) [Bluray-1080p]", "Foo Bar")]
        [TestCase("Foo.Bar.2011.2160p.HEVC.x265-GRP2", "Foo Bar")]
        [TestCase("The.Foo.Bar.2011", "Foo Bar")]
        [TestCase("Foo Bar", "The Foo Bar")]
        [TestCase("Foo Bar, The", "The Foo Bar")]
        [TestCase("Its.Foos.Bar.2011", "It's Foo's Bar!")]
        [TestCase("Foo.and.Bar.2011", "Foo & Bar")]
        [TestCase("Foo.Bar.Uncut.GERMAN.2011.DVDRip", "Foo Bar")]
        [TestCase("Pokémon.Party.2011", "Pokemon Party")]
        [TestCase("FooBar.2011", "Foo Bar")]
        [TestCase("Foo.2.2011.1080p", "Foo 2")]
        [TestCase("Foo.II.2011.1080p", "Foo 2")]
        [TestCase("Foo.2.2011.1080p", "Foo II")]
        [TestCase("Foo.Vol.2.2011.1080p", "Foo 2")]
        [TestCase("Foo.Vol.02.2011.1080p", "Foo Volume 2")]
        [TestCase("Foo.Vol2.2011.1080p", "Foo Vol. 2")]
        [TestCase("Foo.Part.II.2011.1080p", "Foo Part 2")]
        [TestCase("Foo.Volume.X.DVDRip", "Foo 10")]
        [TestCase("18.And.Eager.3.2011.DVDRip", "18 and Eager 3")]
        public void should_match(string name, string title)
        {
            MovieTitleMatcher.Match(name, title).IsExact.Should().BeTrue();
        }

        [TestCase("Foo.2.2011.1080p", "Foo")]
        [TestCase("Foo.2011.1080p", "Foo 2")]
        [TestCase("Foo.2.2011.1080p", "Foo 3")]
        [TestCase("Foo.II.2011", "Foo III")]
        [TestCase("Foo.Vol.12.2011", "Foo Vol. 1")]
        [TestCase("Foo.Part.2.2011", "Foo")]
        [TestCase("Foo.21.2011", "Foo 2")]
        [TestCase("Foo Bar", "Foo")]
        [TestCase("Foo", "Foo Bar")]
        [TestCase("More.Foo.Bar.2011", "Foo Bar")]
        [TestCase("Foo.Bar.Behind.The.Scenes.2011", "Foo Bar")]
        [TestCase("Foo.Bar.Trailer.1080p", "Foo Bar")]
        [TestCase("Foo.Bar.cd1", "Foo Bar")]
        [TestCase("Foo.Bar.1080p.Part2", "Foo Bar")]
        [TestCase("Foo.Bar.Scene.3.1080p", "Foo Bar")]
        [TestCase("", "Foo")]
        [TestCase("Foo", "")]
        [TestCase(null, null)]
        public void should_not_match(string name, string title)
        {
            MovieTitleMatcher.Match(name, title).IsExact.Should().BeFalse();
        }

        [TestCase("Studio.Name.Foo.Bar.2011.1080p")]
        [TestCase("StudioName - Foo Bar - 2011")]
        [TestCase("Foo.Bar.Studio.Name.2011.1080p")]
        public void should_recognise_the_studio(string name)
        {
            var match = MovieTitleMatcher.Match(name, "Foo Bar", "Studio Name (Network)");

            match.IsExact.Should().BeTrue();
            match.NamesStudio.Should().BeTrue();
            match.Year.Should().Be(2011);
        }

        [Test]
        public void should_allow_performers_after_the_title()
        {
            MovieTitleMatcher.Match("Foo Bar - Jane Doe, Mary Roe (2011)", "Foo Bar", null, new[] { "Jane Doe", "Mary Roe" }).IsExact.Should().BeTrue();
            MovieTitleMatcher.Match("Foo Bar - Jane Doe (2011)", "Foo Bar").IsExact.Should().BeFalse();
        }

        [TestCase("Foo.Bar.2011.1080p", 2011)]
        [TestCase("Foo Bar 2011-05-04", 2011)]
        [TestCase("Foo.Bar.1080p", null)]
        [TestCase("Foo.Bar.1920x1080", null)]
        [TestCase("2001.A.Foo", null)]
        public void should_find_the_year(string name, int? year)
        {
            MovieTitleMatcher.GetYear(name).Should().Be(year);
        }

        [Test]
        public void should_keep_a_year_that_belongs_to_the_title()
        {
            MovieTitleMatcher.Match("Foo.2000.2011.DVDRip", "Foo 2000").Year.Should().Be(2011);
        }

        [Test]
        public void should_flag_single_word_titles()
        {
            MovieTitleMatcher.Match("Pirates.1080p", "Pirates").IsSingleWord.Should().BeTrue();
            MovieTitleMatcher.Match("Pirates.2.1080p", "Pirates 2").IsSingleWord.Should().BeFalse();
        }

        [TestCase("Foo.Bar.2011.XXX.1080p.WEB-DL.H264-GRP", "foo bar")]
        [TestCase("Foo.Bar.Vol.3.DVDRip", "foo bar 3")]
        [TestCase("Foo Bar", "foo bar")]
        public void should_make_a_search_title(string name, string expected)
        {
            MovieTitleMatcher.GetSearchTitle(name).Should().Be(expected);
        }

        [Test]
        public void should_only_call_titles_with_the_same_numbers_similar()
        {
            MovieTitleMatcher.Similarity("Foo.Bar.Baz.Extra.2011", "Foo Bar Baz").Should().BeGreaterThan(0);
            MovieTitleMatcher.Similarity("Foo.Bar.Baz.2", "Foo Bar Baz").Should().Be(0);
            MovieTitleMatcher.Similarity("Something.Else", "Foo Bar Baz").Should().Be(0);
        }
    }
}
