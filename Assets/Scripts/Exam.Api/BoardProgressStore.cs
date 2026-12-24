using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace ExamCards.Exam.Api
{
    /// <summary>
    /// Keeps the <see cref="BoardProgress"/> of every game being played, one file per round in a folder beside
    /// <see cref="FileName"/>, so games survive the app being closed (Android kills a backgrounded app without
    /// warning) and the player can pick any of them up again. Files, not <c>PlayerPrefs</c>: a board's ids are more
    /// than the 2 KB a preference should hold. A broken or unwritable file only loses that resume, never stops play.
    /// The single file older versions wrote is moved into the folder the first time the store is read.
    /// </summary>
    public sealed class BoardProgressStore
    {
        public const string FileName = "board-progress.json";

        /// <summary>The most games kept; saving past it drops the least recently saved.</summary>
        public const int MaxSaves = 20;

        readonly string _path;
        readonly string _folder;

        /// <param name="path">Where the older single save was kept; the folder of saves is beside it.</param>
        public BoardProgressStore(string path)
        {
            _path = string.IsNullOrEmpty(path) ? throw new ArgumentException("No path.", nameof(path)) : path;
            _folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_path)) ?? string.Empty,
                Path.GetFileNameWithoutExtension(_path));
        }

        /// <summary>The store in the app's persistent data. Call on the main thread.</summary>
        public static BoardProgressStore Default() =>
            new BoardProgressStore(Path.Combine(Application.persistentDataPath, FileName));

        /// <returns>The most recently saved game, or null when none is saved or can be read.</returns>
        public BoardProgress Load() => LoadAll().FirstOrDefault();

        /// <returns>That round's saved game, or null when it isn't saved or can't be read.</returns>
        public BoardProgress Load(string roundId)
        {
            if (string.IsNullOrEmpty(roundId))
                return null;
            MigrateOlderSave();
            return Read(FileOf(roundId));
        }

        /// <returns>Every usable saved game, the most recently saved first.</returns>
        public List<BoardProgress> LoadAll()
        {
            MigrateOlderSave();
            var all = new List<BoardProgress>();
            try
            {
                if (!Directory.Exists(_folder))
                    return all;
                foreach (var file in Directory.GetFiles(_folder, "*.json"))
                {
                    var progress = Read(file);
                    if (progress != null)
                        all.Add(progress);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't list the saved boards: {e.Message}");
            }
            return all.OrderByDescending(progress => progress.savedAtUtc ?? string.Empty, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// Writes beside the file and then swaps it in, so being killed halfway leaves the previous save. Stamps
        /// <see cref="BoardProgress.savedAtUtc"/> and drops the oldest saves past <see cref="MaxSaves"/>.
        /// </summary>
        public void Save(BoardProgress progress)
        {
            if (progress == null)
                throw new ArgumentNullException(nameof(progress));
            if (string.IsNullOrEmpty(progress.roundId))
                return;
            try
            {
                progress.savedAtUtc = DateTime.UtcNow.ToString("o");
                Write(progress);
                Trim();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't save the board: {e.Message}");
            }
        }

        /// <summary>The JSON a save is written as, on the device and on the server.</summary>
        public static string ToJson(BoardProgress progress) => JsonUtility.ToJson(progress);

        /// <summary>
        /// Takes in saves kept elsewhere (the server's, after a reinstall): each usable one this store lacks, or holds
        /// an older copy of, is written as it is, with its own <see cref="BoardProgress.savedAtUtc"/>. A broken one is
        /// skipped.
        /// </summary>
        /// <returns>How many saves were written.</returns>
        public int Merge(IEnumerable<string> saves)
        {
            if (saves == null)
                return 0;
            var written = 0;
            try
            {
                foreach (var json in saves)
                {
                    BoardProgress progress;
                    try
                    {
                        progress = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<BoardProgress>(json);
                    }
                    catch (ArgumentException)
                    {
                        progress = null;
                    }
                    if (progress is not { IsUsable: true })
                        continue;
                    var held = Load(progress.roundId);
                    if (held != null && string.CompareOrdinal(held.savedAtUtc ?? string.Empty,
                            progress.savedAtUtc ?? string.Empty) >= 0)
                        continue;
                    Write(progress);
                    written++;
                }
                if (written > 0)
                    Trim();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't take in the saved boards: {e.Message}");
            }
            return written;
        }

        public void Delete(string roundId)
        {
            if (string.IsNullOrEmpty(roundId))
                return;
            try
            {
                File.Delete(FileOf(roundId));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't delete the saved board: {e.Message}");
            }
        }

        string FileOf(string roundId)
        {
            // A round id is the server's; keep it from naming anything but a file in the folder.
            var name = string.Concat(roundId.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_'));
            return Path.Combine(_folder, name + ".json");
        }

        static BoardProgress Read(string file)
        {
            try
            {
                if (!File.Exists(file))
                    return null;
                var progress = JsonUtility.FromJson<BoardProgress>(File.ReadAllText(file));
                return progress is { IsUsable: true } ? progress : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't read the saved board: {e.Message}");
                return null;
            }
        }

        /// <summary>Moves the single save older versions wrote into the folder; an unreadable one is dropped.</summary>
        void MigrateOlderSave()
        {
            try
            {
                if (!File.Exists(_path))
                    return;
                var older = Read(_path);
                if (older != null)
                {
                    if (string.IsNullOrEmpty(older.savedAtUtc))
                        older.savedAtUtc = File.GetLastWriteTimeUtc(_path).ToString("o");
                    Write(older);
                }
                File.Delete(_path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Couldn't move the saved board: {e.Message}");
            }
        }

        /// <summary>Writes beside the file, then swaps it in.</summary>
        void Write(BoardProgress progress)
        {
            Directory.CreateDirectory(_folder);
            var target = FileOf(progress.roundId);
            var temporary = target + ".tmp";
            File.WriteAllText(temporary, ToJson(progress));
            if (File.Exists(target))
                Replace(temporary, target);
            else
                File.Move(temporary, target);
        }

        /// <summary>
        /// Drops the saves played longest ago. By their own time, not the file's: an old save taken in from the server
        /// is a new file.
        /// </summary>
        void Trim()
        {
            var files = Directory.GetFiles(_folder, "*.json");
            if (files.Length <= MaxSaves)
                return;
            foreach (var file in files
                         .OrderByDescending(file => Read(file)?.savedAtUtc ?? string.Empty, StringComparer.Ordinal)
                         .Skip(MaxSaves))
                File.Delete(file);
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
    }
}
