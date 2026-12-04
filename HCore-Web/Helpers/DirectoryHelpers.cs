using System;
using System.Collections.Generic;
using System.IO;

namespace HCore.Web.Helpers
{
    public static class DirectoryHelpers
    {
        /// <summary>
        /// Deletes the content of a directory and keeps the directory itself. An entry another process still holds is
        /// skipped and returned, so a lock cannot stop the caller, for example a service starting up.
        /// </summary>
        public static IReadOnlyList<string> ClearDirectory(string directoryName)
        {
            var skippedPaths = new List<string>();

            ClearDirectory(new DirectoryInfo(directoryName), skippedPaths);

            return skippedPaths;
        }

        private static void ClearDirectory(DirectoryInfo directoryInfo, List<string> skippedPaths)
        {
            foreach (var fileInfo in directoryInfo.GetFiles())
            {
                TryDelete(fileInfo.FullName, fileInfo.Delete, skippedPaths);
            }

            foreach (var subDirectoryInfo in directoryInfo.GetDirectories())
            {
                ClearDirectory(subDirectoryInfo, skippedPaths);

                // fails as well when a skipped entry is still inside
                TryDelete(subDirectoryInfo.FullName, () => subDirectoryInfo.Delete(), skippedPaths);
            }
        }

        private static void TryDelete(string path, Action delete, List<string> skippedPaths)
        {
            try
            {
                delete();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                skippedPaths.Add(path);
            }
        }
    }
}
