using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LimpiadorTemp
{
    public class DuplicateFileItem : INotifyPropertyChanged
    {
        private bool _isSelectedForDelete;
        private bool _isRecommendedKeep;

        public int GroupNumber { get; set; }
        public string Hash { get; set; }
        public string FullPath { get; set; }
        public string FileName { get; set; }
        public string DirectoryPath { get; set; }
        public long SizeBytes { get; set; }
        public DateTime LastWriteTime { get; set; }

        public string FormattedSize
        {
            get { return CleanerEngine.FormatBytes(SizeBytes); }
        }

        public string LastWriteText
        {
            get { return LastWriteTime.ToString("yyyy-MM-dd HH:mm"); }
        }

        public bool IsSelectedForDelete
        {
            get { return _isSelectedForDelete; }
            set
            {
                if (_isSelectedForDelete != value)
                {
                    _isSelectedForDelete = value;
                    OnPropertyChanged("IsSelectedForDelete");
                }
            }
        }

        public bool IsRecommendedKeep
        {
            get { return _isRecommendedKeep; }
            set
            {
                if (_isRecommendedKeep != value)
                {
                    _isRecommendedKeep = value;
                    OnPropertyChanged("IsRecommendedKeep");
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }

    public class DuplicateGroup
    {
        public int GroupNumber { get; set; }
        public string Hash { get; set; }
        public long SizeBytes { get; set; }
        public List<DuplicateFileItem> Items { get; set; }

        public DuplicateGroup()
        {
            Items = new List<DuplicateFileItem>();
        }

        public int FileCount
        {
            get { return Items.Count; }
        }

        public long WastedBytes
        {
            get { return Items.Count > 1 ? SizeBytes * (Items.Count - 1) : 0; }
        }

        public string ShortHash
        {
            get
            {
                if (string.IsNullOrEmpty(Hash)) return string.Empty;
                return Hash.Length > 10 ? Hash.Substring(0, 10) : Hash;
            }
        }

        public string HeaderText
        {
            get
            {
                return string.Format("Grupo #{0}  —  {1} copias  ·  {2} c/u  ·  Espacio duplicado: {3}  ·  SHA-256: {4}",
                    GroupNumber,
                    FileCount,
                    CleanerEngine.FormatBytes(SizeBytes),
                    CleanerEngine.FormatBytes(WastedBytes),
                    ShortHash);
            }
        }
    }

    public class DuplicateScanOptions
    {
        public string RootPath { get; set; }
        public bool IncludeSubdirectories { get; set; }
        public long MinimumSizeBytes { get; set; }
        public bool SkipHiddenAndSystem { get; set; }

        public DuplicateScanOptions()
        {
            IncludeSubdirectories = true;
            MinimumSizeBytes = 1024; // 1 KB default
            SkipHiddenAndSystem = true;
        }
    }

    public class DuplicateScanResult
    {
        public List<DuplicateGroup> Groups { get; set; }
        public int TotalFilesScanned { get; set; }
        public int SkippedInaccessible { get; set; }
        public long TotalWastedBytes { get; set; }
        public TimeSpan Elapsed { get; set; }

        public DuplicateScanResult()
        {
            Groups = new List<DuplicateGroup>();
        }
    }

    public class DuplicateDeleteSummary
    {
        public int FilesDeleted { get; set; }
        public int FilesFailed { get; set; }
        public long BytesFreed { get; set; }
        public bool SentToRecycleBin { get; set; }
        public List<string> Errors { get; set; }

        public DuplicateDeleteSummary()
        {
            Errors = new List<string>();
        }
    }

    public class MinSizeOption
    {
        public string Label { get; set; }
        public long Bytes { get; set; }

        public override string ToString()
        {
            return Label;
        }
    }

    public enum KeepStrategy
    {
        Oldest,
        Newest,
        ShortestPath
    }

    public static class DuplicateFinderEngine
    {
        private const int PartialReadBytes = 4096;
        private const int StreamBufferSize = 65536;

        // Protected Windows system directories to skip if scanning a broad drive/profile
        private static readonly HashSet<string> ProtectedDirNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "$Recycle.Bin",
            "System Volume Information",
            "Windows",
            "ProgramData",
            "Program Files",
            "Program Files (x86)",
            "Recovery",
            "WinSxS",
            "AppData"
        };

        // Shell32 Recycle Bin file deletion P/Invoke
        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

        public static List<MinSizeOption> GetMinSizeOptions()
        {
            List<MinSizeOption> list = new List<MinSizeOption>();
            list.Add(new MinSizeOption { Label = "Cualquier tamaño (> 0 B)", Bytes = 1 });
            list.Add(new MinSizeOption { Label = "Al menos 1 KB (recomendado)", Bytes = 1024 });
            list.Add(new MinSizeOption { Label = "Al menos 100 KB", Bytes = 100 * 1024 });
            list.Add(new MinSizeOption { Label = "Al menos 1 MB", Bytes = 1024 * 1024 });
            list.Add(new MinSizeOption { Label = "Al menos 10 MB", Bytes = 10 * 1024 * 1024 });
            return list;
        }

        public static string GetDefaultScanFolder()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string downloads = Path.Combine(profile, "Downloads");
            if (Directory.Exists(downloads))
            {
                return downloads;
            }
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (Directory.Exists(docs))
            {
                return docs;
            }
            return profile;
        }

        public static Task<DuplicateScanResult> FindDuplicatesAsync(
            DuplicateScanOptions options,
            IProgress<ScanProgressInfo> progress,
            CancellationToken cancellationToken)
        {
            return Task.Run(delegate
            {
                Stopwatch sw = Stopwatch.StartNew();
                DuplicateScanResult result = new DuplicateScanResult();

                if (options == null || string.IsNullOrEmpty(options.RootPath) || !Directory.Exists(options.RootPath))
                {
                    sw.Stop();
                    result.Elapsed = sw.Elapsed;
                    return result;
                }

                // Stage 1: Enumerate files and group by exact byte size
                Report(progress, 5, "Fase 1/3: Explorando archivos y agrupando por tamaño...", null);

                Dictionary<long, List<FileInfo>> bySize = new Dictionary<long, List<FileInfo>>();
                int scannedCount = 0;
                int skippedCount = 0;

                EnumerateFilesSafe(options, bySize, ref scannedCount, ref skippedCount, progress, cancellationToken);
                result.TotalFilesScanned = scannedCount;
                result.SkippedInaccessible = skippedCount;

                // Filter to size buckets with 2+ files
                List<List<FileInfo>> sizeCandidates = new List<List<FileInfo>>();
                int totalSizeCandidates = 0;
                foreach (KeyValuePair<long, List<FileInfo>> kv in bySize)
                {
                    if (kv.Value.Count >= 2)
                    {
                        sizeCandidates.Add(kv.Value);
                        totalSizeCandidates += kv.Value.Count;
                    }
                }
                bySize.Clear();

                if (totalSizeCandidates == 0)
                {
                    sw.Stop();
                    result.Elapsed = sw.Elapsed;
                    Report(progress, 100, "Búsqueda completada: no se encontraron duplicados.",
                        string.Format("[Duplicados] {0:N0} archivos revisados, 0 duplicados.", scannedCount));
                    return result;
                }

                // Stage 2: Fast partial hash (first 4 KB + last 4 KB)
                Report(progress, 30,
                    string.Format("Fase 2/3: Comparación rápida de {0:N0} candidatos por tamaño...", totalSizeCandidates),
                    null);

                Dictionary<string, List<FileInfo>> byPartialHash = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
                int processedPartial = 0;

                for (int i = 0; i < sizeCandidates.Count; i++)
                {
                    List<FileInfo> bucket = sizeCandidates[i];
                    for (int j = 0; j < bucket.Count; j++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        FileInfo fi = bucket[j];
                        processedPartial++;

                        string partialKey = ComputePartialHashSafe(fi);
                        if (partialKey != null)
                        {
                            string compositeKey = fi.Length.ToString() + ":" + partialKey;
                            List<FileInfo> list;
                            if (!byPartialHash.TryGetValue(compositeKey, out list))
                            {
                                list = new List<FileInfo>();
                                byPartialHash[compositeKey] = list;
                            }
                            list.Add(fi);
                        }
                        else
                        {
                            result.SkippedInaccessible++;
                        }

                        if (processedPartial % 40 == 0)
                        {
                            int pct = 30 + (int)(((double)processedPartial / Math.Max(1, totalSizeCandidates)) * 30.0);
                            Report(progress, pct,
                                string.Format("Fase 2/3: Hash rápido ({0:N0}/{1:N0})...", processedPartial, totalSizeCandidates),
                                null);
                        }
                    }
                }

                // Filter to partial-hash buckets with 2+ files
                List<List<FileInfo>> partialCandidates = new List<List<FileInfo>>();
                int totalFullCandidates = 0;
                foreach (KeyValuePair<string, List<FileInfo>> kv in byPartialHash)
                {
                    if (kv.Value.Count >= 2)
                    {
                        partialCandidates.Add(kv.Value);
                        totalFullCandidates += kv.Value.Count;
                    }
                }
                byPartialHash.Clear();

                if (totalFullCandidates == 0)
                {
                    sw.Stop();
                    result.Elapsed = sw.Elapsed;
                    Report(progress, 100, "Búsqueda completada: no se encontraron duplicados.",
                        string.Format("[Duplicados] {0:N0} archivos revisados, 0 duplicados.", scannedCount));
                    return result;
                }

                // Stage 3: Full SHA-256 verification (100% byte-for-byte accurate)
                Report(progress, 60,
                    string.Format("Fase 3/3: Verificando SHA-256 completo en {0:N0} archivos...", totalFullCandidates),
                    null);

                Dictionary<string, List<FileInfo>> byFullHash = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
                int processedFull = 0;

                for (int i = 0; i < partialCandidates.Count; i++)
                {
                    List<FileInfo> bucket = partialCandidates[i];
                    for (int j = 0; j < bucket.Count; j++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        FileInfo fi = bucket[j];
                        processedFull++;

                        string fullHash = ComputeFullSha256Safe(fi, cancellationToken);
                        if (fullHash != null)
                        {
                            List<FileInfo> list;
                            if (!byFullHash.TryGetValue(fullHash, out list))
                            {
                                list = new List<FileInfo>();
                                byFullHash[fullHash] = list;
                            }
                            list.Add(fi);
                        }
                        else
                        {
                            result.SkippedInaccessible++;
                        }

                        if (processedFull % 10 == 0 || processedFull == totalFullCandidates)
                        {
                            int pct = 60 + (int)(((double)processedFull / Math.Max(1, totalFullCandidates)) * 38.0);
                            Report(progress, pct,
                                string.Format("Fase 3/3: Verificando SHA-256 ({0:N0}/{1:N0})...", processedFull, totalFullCandidates),
                                null);
                        }
                    }
                }

                // Build DuplicateGroups sorted by wasted space descending
                List<DuplicateGroup> groups = new List<DuplicateGroup>();
                foreach (KeyValuePair<string, List<FileInfo>> kv in byFullHash)
                {
                    if (kv.Value.Count < 2) continue;

                    DuplicateGroup grp = new DuplicateGroup
                    {
                        Hash = kv.Key,
                        SizeBytes = kv.Value[0].Length
                    };

                    // Sort files inside group by LastWriteTime ascending (oldest first)
                    kv.Value.Sort(delegate(FileInfo a, FileInfo b)
                    {
                        int cmp = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                        if (cmp != 0) return cmp;
                        return string.Compare(a.FullName, b.FullName, StringComparison.OrdinalIgnoreCase);
                    });

                    for (int k = 0; k < kv.Value.Count; k++)
                    {
                        FileInfo fi = kv.Value[k];
                        grp.Items.Add(new DuplicateFileItem
                        {
                            Hash = kv.Key,
                            FullPath = fi.FullName,
                            FileName = fi.Name,
                            DirectoryPath = fi.DirectoryName ?? string.Empty,
                            SizeBytes = fi.Length,
                            LastWriteTime = fi.LastWriteTime
                        });
                    }

                    groups.Add(grp);
                }

                groups.Sort(delegate(DuplicateGroup a, DuplicateGroup b)
                {
                    return b.WastedBytes.CompareTo(a.WastedBytes);
                });

                long totalWasted = 0;
                for (int i = 0; i < groups.Count; i++)
                {
                    groups[i].GroupNumber = i + 1;
                    totalWasted += groups[i].WastedBytes;
                    for (int j = 0; j < groups[i].Items.Count; j++)
                    {
                        groups[i].Items[j].GroupNumber = i + 1;
                    }
                }

                // Apply default safe selection (keep oldest, mark newer copies)
                ApplyKeepStrategy(groups, KeepStrategy.Oldest);

                result.Groups = groups;
                result.TotalWastedBytes = totalWasted;
                sw.Stop();
                result.Elapsed = sw.Elapsed;

                Report(progress, 100,
                    string.Format("Encontrados {0:N0} grupos duplicados ({1} recuperables) en {2:N1} s.",
                        groups.Count, CleanerEngine.FormatBytes(totalWasted), sw.Elapsed.TotalSeconds),
                    string.Format("[Duplicados] {0:N0} archivos analizados -> {1:N0} grupos duplicados ({2} duplicados).",
                        scannedCount, groups.Count, CleanerEngine.FormatBytes(totalWasted)));

                return result;
            }, cancellationToken);
        }

        public static void ApplyKeepStrategy(IList<DuplicateGroup> groups, KeepStrategy strategy)
        {
            if (groups == null) return;

            for (int i = 0; i < groups.Count; i++)
            {
                List<DuplicateFileItem> items = groups[i].Items;
                if (items.Count < 2) continue;

                int keepIndex = 0;
                for (int j = 1; j < items.Count; j++)
                {
                    if (strategy == KeepStrategy.Oldest)
                    {
                        if (items[j].LastWriteTime < items[keepIndex].LastWriteTime)
                        {
                            keepIndex = j;
                        }
                    }
                    else if (strategy == KeepStrategy.Newest)
                    {
                        if (items[j].LastWriteTime > items[keepIndex].LastWriteTime)
                        {
                            keepIndex = j;
                        }
                    }
                    else if (strategy == KeepStrategy.ShortestPath)
                    {
                        if (items[j].FullPath.Length < items[keepIndex].FullPath.Length)
                        {
                            keepIndex = j;
                        }
                    }
                }

                for (int j = 0; j < items.Count; j++)
                {
                    bool keep = (j == keepIndex);
                    items[j].IsRecommendedKeep = keep;
                    items[j].IsSelectedForDelete = !keep;
                }
            }
        }

        public static void ClearSelections(IList<DuplicateGroup> groups)
        {
            if (groups == null) return;
            for (int i = 0; i < groups.Count; i++)
            {
                List<DuplicateFileItem> items = groups[i].Items;
                for (int j = 0; j < items.Count; j++)
                {
                    items[j].IsSelectedForDelete = false;
                }
            }
        }

        public static int CountFullySelectedGroups(IList<DuplicateGroup> groups)
        {
            int count = 0;
            if (groups == null) return 0;

            for (int i = 0; i < groups.Count; i++)
            {
                List<DuplicateFileItem> items = groups[i].Items;
                if (items.Count == 0) continue;

                bool allSelected = true;
                for (int j = 0; j < items.Count; j++)
                {
                    if (!items[j].IsSelectedForDelete)
                    {
                        allSelected = false;
                        break;
                    }
                }
                if (allSelected) count++;
            }
            return count;
        }

        public static Task<DuplicateDeleteSummary> DeleteSelectedDuplicatesAsync(
            IList<DuplicateFileItem> itemsToDelete,
            bool sendToRecycleBin,
            IProgress<ScanProgressInfo> progress,
            CancellationToken cancellationToken)
        {
            return Task.Run(delegate
            {
                DuplicateDeleteSummary summary = new DuplicateDeleteSummary
                {
                    SentToRecycleBin = sendToRecycleBin
                };

                int total = itemsToDelete.Count;
                for (int i = 0; i < total; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    DuplicateFileItem item = itemsToDelete[i];

                    if (progress != null)
                    {
                        int pct = (int)(((double)i / Math.Max(1, total)) * 100.0);
                        progress.Report(new ScanProgressInfo
                        {
                            Percentage = pct,
                            Message = string.Format("Eliminando ({0}/{1}): {2}", i + 1, total, item.FileName)
                        });
                    }

                    try
                    {
                        if (!File.Exists(item.FullPath))
                        {
                            continue;
                        }

                        bool deleted;
                        if (sendToRecycleBin)
                        {
                            deleted = DeleteToRecycleBin(item.FullPath);
                        }
                        else
                        {
                            FileInfo fi = new FileInfo(item.FullPath);
                            if ((fi.Attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                            {
                                fi.Attributes = fi.Attributes & ~FileAttributes.ReadOnly;
                            }
                            fi.Delete();
                            deleted = true;
                        }

                        if (deleted)
                        {
                            summary.FilesDeleted++;
                            summary.BytesFreed += item.SizeBytes;
                        }
                        else
                        {
                            summary.FilesFailed++;
                            summary.Errors.Add("No se pudo mover a la Papelera: " + item.FullPath);
                        }
                    }
                    catch (Exception ex)
                    {
                        summary.FilesFailed++;
                        summary.Errors.Add(string.Format("{0}: {1}", item.FullPath, ex.Message));
                    }
                }

                if (progress != null)
                {
                    progress.Report(new ScanProgressInfo
                    {
                        Percentage = 100,
                        Message = "Eliminación de duplicados completada."
                    });
                }

                return summary;
            }, cancellationToken);
        }

        private static bool DeleteToRecycleBin(string path)
        {
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT();
            op.wFunc = FO_DELETE;
            // Double null-terminated string required by SHFileOperation
            op.pFrom = path + "\0\0";
            op.fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI);
            int res = SHFileOperation(ref op);
            return res == 0 && !op.fAnyOperationsAborted;
        }

        private static void EnumerateFilesSafe(
            DuplicateScanOptions options,
            Dictionary<long, List<FileInfo>> bySize,
            ref int scannedCount,
            ref int skippedCount,
            IProgress<ScanProgressInfo> progress,
            CancellationToken token)
        {
            string normalizedRoot = Path.GetFullPath(options.RootPath).TrimEnd('\\');
            Stack<string> pending = new Stack<string>();
            pending.Push(normalizedRoot);

            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                string current = pending.Pop();

                string[] files = null;
                try
                {
                    files = Directory.GetFiles(current);
                }
                catch
                {
                    skippedCount++;
                }

                if (files != null)
                {
                    for (int i = 0; i < files.Length; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            FileInfo fi = new FileInfo(files[i]);
                            if (!fi.Exists) continue;
                            if ((fi.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint) continue;
                            if (options.SkipHiddenAndSystem &&
                                ((fi.Attributes & FileAttributes.System) == FileAttributes.System ||
                                 (fi.Attributes & FileAttributes.Hidden) == FileAttributes.Hidden))
                            {
                                continue;
                            }

                            long len = fi.Length;
                            if (len < options.MinimumSizeBytes || len <= 0)
                            {
                                continue;
                            }

                            List<FileInfo> bucket;
                            if (!bySize.TryGetValue(len, out bucket))
                            {
                                bucket = new List<FileInfo>();
                                bySize[len] = bucket;
                            }
                            bucket.Add(fi);
                            scannedCount++;

                            if (scannedCount % 250 == 0)
                            {
                                Report(progress, 15,
                                    string.Format("Fase 1/3: {0:N0} archivos encontrados...", scannedCount),
                                    null);
                            }
                        }
                        catch
                        {
                            skippedCount++;
                        }
                    }
                }

                if (!options.IncludeSubdirectories)
                {
                    continue;
                }

                string[] subDirs = null;
                try
                {
                    subDirs = Directory.GetDirectories(current);
                }
                catch
                {
                    skippedCount++;
                }

                if (subDirs != null)
                {
                    for (int i = 0; i < subDirs.Length; i++)
                    {
                        try
                        {
                            DirectoryInfo di = new DirectoryInfo(subDirs[i]);
                            if ((di.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                            {
                                continue;
                            }
                            if (options.SkipHiddenAndSystem &&
                                ((di.Attributes & FileAttributes.System) == FileAttributes.System ||
                                 (di.Attributes & FileAttributes.Hidden) == FileAttributes.Hidden))
                            {
                                continue;
                            }
                            if (ProtectedDirNames.Contains(di.Name))
                            {
                                continue;
                            }
                            pending.Push(subDirs[i]);
                        }
                        catch
                        {
                            skippedCount++;
                        }
                    }
                }
            }
        }

        private static string ComputePartialHashSafe(FileInfo fi)
        {
            try
            {
                using (FileStream fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 sha = SHA256.Create())
                {
                    if (fs.Length <= PartialReadBytes * 2)
                    {
                        byte[] all = new byte[fs.Length];
                        int read = ReadExact(fs, all, 0, all.Length);
                        byte[] hash = sha.ComputeHash(all, 0, read);
                        return BytesToHex(hash);
                    }
                    else
                    {
                        byte[] combined = new byte[PartialReadBytes * 2];
                        int r1 = ReadExact(fs, combined, 0, PartialReadBytes);
                        fs.Seek(-PartialReadBytes, SeekOrigin.End);
                        int r2 = ReadExact(fs, combined, PartialReadBytes, PartialReadBytes);
                        byte[] hash = sha.ComputeHash(combined, 0, r1 + r2);
                        return BytesToHex(hash);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static string ComputeFullSha256Safe(FileInfo fi, CancellationToken token)
        {
            try
            {
                using (FileStream fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, StreamBufferSize))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] buffer = new byte[StreamBufferSize];
                    int read;
                    while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        sha.TransformBlock(buffer, 0, read, null, 0);
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    return BytesToHex(sha.Hash);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        private static int ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = stream.Read(buffer, offset + total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        private static string BytesToHex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2"));
            }
            return sb.ToString();
        }

        private static void Report(IProgress<ScanProgressInfo> progress, int pct, string msg, string logLine)
        {
            if (progress != null)
            {
                progress.Report(new ScanProgressInfo
                {
                    Percentage = pct,
                    Message = msg,
                    LogLine = logLine
                });
            }
        }

        /// <summary>
        /// Isolated self-test for duplicate detection (3-stage SHA-256), false-positive rejection,
        /// smart keep strategy, and deletion.
        /// </summary>
        public static bool RunSelfTest(out string report)
        {
            StringBuilder sb = new StringBuilder();
            string sandbox = Path.Combine(Path.GetTempPath(), "LimpiadorTemp_DupTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(sandbox);
                string sub = Path.Combine(sandbox, "copias");
                Directory.CreateDirectory(sub);

                // Create 3 identical 16 KB files (1 original + 2 copies)
                byte[] payloadA = new byte[16384];
                for (int i = 0; i < payloadA.Length; i++) payloadA[i] = (byte)(i % 251);

                // Create 2 files with SAME size, SAME first 4KB, SAME last 4KB, but DIFFERENT middle byte!
                // This proves Stage 3 full SHA-256 prevents partial-hash false positives.
                byte[] payloadB1 = new byte[16384];
                byte[] payloadB2 = new byte[16384];
                Buffer.BlockCopy(payloadA, 0, payloadB1, 0, payloadA.Length);
                Buffer.BlockCopy(payloadA, 0, payloadB2, 0, payloadA.Length);
                payloadB1[8000] = 0xAA;
                payloadB2[8000] = 0xBB;

                string orig = Path.Combine(sandbox, "documento.bin");
                string copy1 = Path.Combine(sandbox, "documento_copia1.bin");
                string copy2 = Path.Combine(sub, "documento_copia2.bin");
                string nearMatch1 = Path.Combine(sandbox, "casi_igual_1.bin");
                string nearMatch2 = Path.Combine(sandbox, "casi_igual_2.bin");
                string uniqueFile = Path.Combine(sandbox, "unico.bin");

                File.WriteAllBytes(orig, payloadA);
                File.WriteAllBytes(copy1, payloadA);
                File.WriteAllBytes(copy2, payloadA);
                File.WriteAllBytes(nearMatch1, payloadB1);
                File.WriteAllBytes(nearMatch2, payloadB2);
                File.WriteAllBytes(uniqueFile, new byte[2048]);

                File.SetLastWriteTimeUtc(orig, DateTime.UtcNow.AddDays(-3));
                File.SetLastWriteTimeUtc(copy1, DateTime.UtcNow.AddDays(-2));
                File.SetLastWriteTimeUtc(copy2, DateTime.UtcNow.AddDays(-1));

                DuplicateScanOptions opts = new DuplicateScanOptions
                {
                    RootPath = sandbox,
                    IncludeSubdirectories = true,
                    MinimumSizeBytes = 1024,
                    SkipHiddenAndSystem = false
                };

                DuplicateScanResult scanRes = FindDuplicatesAsync(opts, null, CancellationToken.None).Result;
                sb.AppendLine(string.Format("1. DupScan: grupos={0} (esperado 1), desperdicio={1} (esperado 32768), archivos={2}",
                    scanRes.Groups.Count, scanRes.TotalWastedBytes, scanRes.TotalFilesScanned));

                if (scanRes.Groups.Count != 1 || scanRes.Groups[0].FileCount != 3 || scanRes.TotalWastedBytes != 32768)
                {
                    report = sb.ToString();
                    return false;
                }

                // Verify KeepStrategy.Oldest kept orig and selected copy1 + copy2
                List<DuplicateFileItem> toDelete = new List<DuplicateFileItem>();
                for (int i = 0; i < scanRes.Groups[0].Items.Count; i++)
                {
                    DuplicateFileItem item = scanRes.Groups[0].Items[i];
                    if (item.IsSelectedForDelete) toDelete.Add(item);
                }

                bool origKept = !scanRes.Groups[0].Items[0].IsSelectedForDelete
                    && string.Equals(scanRes.Groups[0].Items[0].FullPath, orig, StringComparison.OrdinalIgnoreCase);

                sb.AppendLine(string.Format("2. Estrategia 'Más antiguo': marcados={0} (esperado 2), originalConservado={1}",
                    toDelete.Count, origKept));

                if (toDelete.Count != 2 || !origKept)
                {
                    report = sb.ToString();
                    return false;
                }

                // Delete permanently in sandbox (not polluting real Recycle Bin during automated test)
                DuplicateDeleteSummary delRes = DeleteSelectedDuplicatesAsync(toDelete, false, null, CancellationToken.None).Result;
                bool origExists = File.Exists(orig);
                bool copiesRemoved = !File.Exists(copy1) && !File.Exists(copy2);
                bool nearMatchesPreserved = File.Exists(nearMatch1) && File.Exists(nearMatch2);

                sb.AppendLine(string.Format("3. Eliminación: eliminados={0}, liberados={1}, origExiste={2}, copiasEliminadas={3}, casiIgualesPreservados={4}",
                    delRes.FilesDeleted, delRes.BytesFreed, origExists, copiesRemoved, nearMatchesPreserved));

                bool ok = delRes.FilesDeleted == 2
                    && delRes.BytesFreed == 32768
                    && origExists
                    && copiesRemoved
                    && nearMatchesPreserved;

                report = sb.ToString();
                return ok;
            }
            catch (Exception ex)
            {
                sb.AppendLine("ERROR: " + ex.ToString());
                report = sb.ToString();
                return false;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(sandbox))
                    {
                        Directory.Delete(sandbox, true);
                    }
                }
                catch
                {
                }
            }
        }
    }
}
