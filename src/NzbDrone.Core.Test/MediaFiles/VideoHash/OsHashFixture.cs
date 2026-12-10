using System.IO;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.VideoHash;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.VideoHash
{
    [TestFixture]
    public class OsHashFixture : CoreTest
    {
        private static MemoryStream Stream(int size, int changeAt = -1)
        {
            var bytes = new byte[size];

            if (changeAt >= 0)
            {
                bytes[changeAt] = 1;
            }

            return new MemoryStream(bytes);
        }

        [Test]
        public void should_be_file_size_for_zero_filled_file()
        {
            OsHash.Compute(Stream(200000)).Should().Be("0000000000030d40");
        }

        [Test]
        public void should_return_null_for_files_smaller_than_one_chunk()
        {
            OsHash.Compute(Stream(1000)).Should().BeNull();
        }

        [Test]
        public void should_ignore_changes_in_the_middle()
        {
            OsHash.Compute(Stream(500000, 250000)).Should().Be(OsHash.Compute(Stream(500000)));
        }

        [Test]
        public void should_change_when_head_or_tail_changes()
        {
            var plain = OsHash.Compute(Stream(500000));

            OsHash.Compute(Stream(500000, 10)).Should().NotBe(plain);
            OsHash.Compute(Stream(500000, 499990)).Should().NotBe(plain);
        }

        [Test]
        public void should_add_little_endian_words()
        {
            // First byte set to 1 adds exactly 1 to the first 64-bit word.
            OsHash.Compute(Stream(200000, 0)).Should().Be("0000000000030d41");
        }
    }
}
