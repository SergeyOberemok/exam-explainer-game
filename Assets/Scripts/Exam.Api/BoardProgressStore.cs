using System;
using System.IO;
using UnityEngine;

namespace ExamCards.Exam.Api
{
    /// <summary>
    /// Keeps the <see cref="BoardProgress"/> in a file, so a board survives the app being closed (Android kills a
    /// backgrounded app without warning). A file, not <c>PlayerPrefs</c>: a board's ids are more than the 2 KB a
    /// preference should hold. A broken or unwritable file only loses the resume, never stops play.
    /// </summary>
    public sealed class BoardProgressStore
    {
        public const string FileName = "board-progress.json";

        readonly string _path;

        public BoardProgressStore(string path)
        {
            _path = string.IsNullOrEmpty(path) ? throw new ArgumentException("No path.", nameof(path)) : path;
        }

        /// <summary>The store in the app's persistent data. Call on the main thread.</summary>
        public static BoardProgressStore Default() =>
            new BoardProgressStore(Path.Combine(Application.persistentDataPath, FileName));

        /// <returns>The saved board, or null when none is saved or it can't be read.</returns>
        public BoardProgress Load()
        {
            try
            {
                if (!File.Exists(_path))
                    return null;
                var progress = JsonUtility.FromJson<BoardProgress>(File.ReadAllText(_path));
                return progress is { IsUsable: true } ? progress : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't read the saved board: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Writes beside the file and then swaps it in, so being killed halfway leaves the previous save.
        /// </summary>
        public void Save(BoardProgress progress)
        {
            if (progress == null)
                throw new ArgumentNullException(nameof(progress));
            try
            {
                var temporary = _path + ".tmp";
                File.WriteAllText(temporary, JsonUtility.ToJson(progress));
                if (File.Exists(_path))
                    Replace(temporary, _path);
                else
                    File.Move(temporary, _path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't save the board: {e.Message}");
            }
        }

        static void Replace(string source, string target)
        {
            try
            {
                File.Replace(source, target, null);
            }
            catch (Exception e) when (e is IOException || e is PlatformNotSupportedException
                || e is UnauthorizedAccessException)
            {
                // A file system that can't swap files: overwrite, rather than keep the older board for good.
                File.Copy(source, target, true);
                File.Delete(source);
            }
        }

        public void Delete()
        {
            try
            {
                File.Delete(_path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't delete the saved board: {e.Message}");
            }
        }
    }
}
