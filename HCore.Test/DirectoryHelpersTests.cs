using System;
using System.IO;
using FluentAssertions;
using HCore.Web.Helpers;
using Xunit;

namespace HCore.Test
{
    public sealed class DirectoryHelpersTests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "hcore-directory-helpers-" + Guid.NewGuid().ToString("N"));

        public DirectoryHelpersTests()
        {
            Directory.CreateDirectory(Path.Combine(_directory, "nested", "deeper"));

            File.WriteAllText(Path.Combine(_directory, "free.txt"), "free");
            File.WriteAllText(Path.Combine(_directory, "nested", "deeper", "free.txt"), "free");
            File.WriteAllText(Path.Combine(_directory, "nested", "locked.txt"), "locked");
        }

        [Fact]
        public void ClearDirectory_ShouldDeleteEverything_AndKeepTheDirectory()
        {
            var skippedPaths = DirectoryHelpers.ClearDirectory(_directory);

            skippedPaths.Should().BeEmpty();
            Directory.Exists(_directory).Should().BeTrue();
            Directory.EnumerateFileSystemEntries(_directory).Should().BeEmpty();
        }

        [Fact]
        public void ClearDirectory_ShouldSkip_AFileAnotherProcessHolds()
        {
            var lockedFile = Path.Combine(_directory, "nested", "locked.txt");

            // FileShare.None stands in for another process holding the file
            using (new FileStream(lockedFile, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var skippedPaths = DirectoryHelpers.ClearDirectory(_directory);

                skippedPaths.Should().BeEquivalentTo([lockedFile, Path.Combine(_directory, "nested")]);
            }

            File.Exists(Path.Combine(_directory, "free.txt")).Should().BeFalse();
            Directory.Exists(Path.Combine(_directory, "nested", "deeper")).Should().BeFalse();
            File.Exists(lockedFile).Should().BeTrue();
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }
}
