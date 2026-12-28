using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LimpiadorTemp
{
    public enum CategoryKind
    {
        DirectoryContents,
        MatchingFiles,
        MultipleDirectories,
        RecycleBin
    }

    public class CleanupCategory : INotifyPropertyChanged
    {
        private bool _isSelected;
        private long _sizeBytes;
        private int _fileCount;
        private int _skippedCount;
        private string _statusText;
        private bool _isAvailable;

        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string DisplayPath { get; set; }
        public List<string> TargetPaths { get; set; }
        public List<string> FilePatterns { get; set; }
        public CategoryKind Kind { get; set; }
        public bool RequiresAdmin { get; set; }
        public bool DefaultSelected { get; set; }

        public CleanupCategory()
        {
            TargetPaths = new List<string>();
            FilePatterns = new List<string>();
            _statusText = "Sin analizar";
            _isAvailable = true;
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged("IsSelected");
                }
            }
        }

        public long SizeBytes
        {
            get { return _sizeBytes; }
            set
            {
                if (_sizeBytes != value)
                {
                    _sizeBytes = value;
                    OnPropertyChanged("SizeBytes");
                    OnPropertyChanged("FormattedSize");
                }
            }
        }

        public string FormattedSize
        {
            get { return CleanerEngine.FormatBytes(_sizeBytes); }
        }

        public int FileCount
        {
            get { return _fileCount; }
            set
            {
                if (_fileCount != value)
                {
                    _fileCount = value;
                    OnPropertyChanged("FileCount");
                    OnPropertyChanged("FileCountText");
                }
            }
        }

        public string FileCountText
        {
            get
            {
                if (_fileCount == 1) return "1 archivo";
                return string.Format("{0:N0} archivos", _fileCount);
            }
        }

        public int SkippedCount
        {
            get { return _skippedCount; }
            set
            {
                if (_skippedCount != value)
                {
                    _skippedCount = value;
                    OnPropertyChanged("SkippedCount");
                }
            }
        }

        public string StatusText
        {
            get { return _statusText; }
            set
            {
                if (_statusText != value)
                {
                    _statusText = value;
                    OnPropertyChanged("StatusText");
                }
            }
        }

        public bool IsAvailable
        {
            get { return _isAvailable; }
            set
            {
                if (_isAvailable != value)
                {
                    _isAvailable = value;
                    OnPropertyChanged("IsAvailable");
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

    public class ScanProgressInfo
    {
        public int Percentage { get; set; }
        public string Message { get; set; }
        public string LogLine { get; set; }
    }

    public class CleanupSummary
    {
        public long TotalBytesFreed { get; set; }
        public int FilesDeleted { get; set; }
        public int DirectoriesDeleted { get; set; }
        public int ItemsSkipped { get; set; }
        public bool WasCancelled { get; set; }
        public TimeSpan Elapsed { get; set; }
        public List<string> LogEntries { get; set; }

        public CleanupSummary()
        {
            LogEntries = new List<string>();
        }
    }

    public class AgeFilterOption
    {
        public string Label { get; set; }
        public TimeSpan MinimumAge { get; set; }

        public override string ToString()
        {
            return Label;
        }
    }

    public static class CleanerEngine
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        private const uint SHERB_NOCONFIRMATION = 0x00000001;
        private const uint SHERB_NOPROGRESSUI = 0x00000002;
        private const uint SHERB_NOSOUND = 0x00000004;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static List<AgeFilterOption> GetAgeFilterOptions()
        {
            List<AgeFilterOption> list = new List<AgeFilterOption>();
            list.Add(new AgeFilterOption { Label = "Todos los archivos", MinimumAge = TimeSpan.Zero });
            list.Add(new AgeFilterOption { Label = "Antigüedad > 1 hora (seguro)", MinimumAge = TimeSpan.FromHours(1) });
            list.Add(new AgeFilterOption { Label = "Antigüedad > 24 horas", MinimumAge = TimeSpan.FromHours(24) });
            list.Add(new AgeFilterOption { Label = "Antigüedad > 7 días", MinimumAge = TimeSpan.FromDays(7) });
            return list;
        }

        public static List<CleanupCategory> CreateDefaultCategories()
        {
            string userTemp = Path.GetTempPath().TrimEnd('\\');
            string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

            List<CleanupCategory> categories = new List<CleanupCategory>();

            // 1. User Temp
            CleanupCategory userTempCat = new CleanupCategory
            {
                Id = "user-temp",
                Name = "Archivos temporales del usuario",
                Description = "Archivos temporales creados por aplicaciones y procesos de tu sesión.",
                DisplayPath = userTemp,
                Kind = CategoryKind.DirectoryContents,
                RequiresAdmin = false,
                DefaultSelected = true,
                IsSelected = true
            };
            userTempCat.TargetPaths.Add(userTemp);
            categories.Add(userTempCat);

            // 2. Windows Temp
            string winTemp = Path.Combine(windowsDir, "Temp");
            CleanupCategory winTempCat = new CleanupCategory
            {
                Id = "win-temp",
                Name = "Temporales del sistema (Windows\\Temp)",
                Description = "Temporales generados por servicios del sistema e instaladores.",
                DisplayPath = winTemp,
                Kind = CategoryKind.DirectoryContents,
                RequiresAdmin = true,
                DefaultSelected = true,
                IsSelected = true
            };
            winTempCat.TargetPaths.Add(winTemp);
            categories.Add(winTempCat);

            // 3. Thumbnail & Icon Cache
            string explorerCache = Path.Combine(localAppData, @"Microsoft\Windows\Explorer");
            CleanupCategory thumbCat = new CleanupCategory
            {
                Id = "thumbnails",
                Name = "Caché de miniaturas de Windows",
                Description = "Archivos thumbcache e iconcache del Explorador (se regeneran automáticamente).",
                DisplayPath = explorerCache,
                Kind = CategoryKind.MatchingFiles,
                RequiresAdmin = false,
                DefaultSelected = true,
                IsSelected = true
            };
            thumbCat.TargetPaths.Add(explorerCache);
            thumbCat.FilePatterns.Add("thumbcache_*.db");
            thumbCat.FilePatterns.Add("iconcache_*.db");
            categories.Add(thumbCat);

            // 4. Windows Error Reporting (WER)
            string userWer = Path.Combine(localAppData, @"Microsoft\Windows\WER");
            string sysWerArchive = Path.Combine(programData, @"Microsoft\Windows\WER\ReportArchive");
            string sysWerQueue = Path.Combine(programData, @"Microsoft\Windows\WER\ReportQueue");
            CleanupCategory werCat = new CleanupCategory
            {
                Id = "wer",
                Name = "Informes de errores de Windows (WER)",
                Description = "Registros antiguos de bloqueos y diagnósticos ya enviados.",
                DisplayPath = userWer + " (+ ProgramData\\WER)",
                Kind = CategoryKind.MultipleDirectories,
                RequiresAdmin = false,
                DefaultSelected = true,
                IsSelected = true
            };
            werCat.TargetPaths.Add(userWer);
            werCat.TargetPaths.Add(sysWerArchive);
            werCat.TargetPaths.Add(sysWerQueue);
            categories.Add(werCat);

            // 5. Browser Caches (Edge & Chrome - ONLY cache folders, never cookies/history/passwords)
            List<string> browserCaches = new List<string>();
            AddBrowserCachePaths(browserCaches, Path.Combine(localAppData, @"Microsoft\Edge\User Data"));
            AddBrowserCachePaths(browserCaches, Path.Combine(localAppData, @"Google\Chrome\User Data"));

            CleanupCategory browserCat = new CleanupCategory
            {
                Id = "browser-cache",
                Name = "Caché de navegadores (Edge y Chrome)",
                Description = "Solo caché de disco y GPU. No borra contraseñas, historial ni cookies.",
                DisplayPath = browserCaches.Count > 0
                    ? string.Format("{0} carpetas de caché detectadas", browserCaches.Count)
                    : "No se detectó caché de Edge o Chrome",
                Kind = CategoryKind.MultipleDirectories,
                RequiresAdmin = false,
                DefaultSelected = false,
                IsSelected = false,
                IsAvailable = browserCaches.Count > 0
            };
            browserCat.TargetPaths.AddRange(browserCaches);
            categories.Add(browserCat);

            // 6. Windows Update Cache
            string wuDownload = Path.Combine(windowsDir, @"SoftwareDistribution\Download");
            CleanupCategory wuCat = new CleanupCategory
            {
                Id = "windows-update",
                Name = "Caché de descargas de Windows Update",
                Description = "Paquetes de actualizaciones ya instaladas en SoftwareDistribution\\Download.",
                DisplayPath = wuDownload,
                Kind = CategoryKind.DirectoryContents,
                RequiresAdmin = true,
                DefaultSelected = false,
                IsSelected = false
            };
            wuCat.TargetPaths.Add(wuDownload);
            categories.Add(wuCat);

            // 7. Prefetch
            string prefetch = Path.Combine(windowsDir, "Prefetch");
            CleanupCategory prefetchCat = new CleanupCategory
            {
                Id = "prefetch",
                Name = "Archivos Prefetch de Windows",
                Description = "Archivos de precarga de aplicaciones antiguas (Windows los reconstruye).",
                DisplayPath = prefetch,
                Kind = CategoryKind.DirectoryContents,
                RequiresAdmin = true,
                DefaultSelected = false,
                IsSelected = false
            };
            prefetchCat.TargetPaths.Add(prefetch);
            categories.Add(prefetchCat);

            // 8. Recycle Bin
            CleanupCategory recycleCat = new CleanupCategory
            {
                Id = "recycle-bin",
                Name = "Papelera de reciclaje",
                Description = "Vacía permanentemente los elementos enviados a la Papelera de reciclaje.",
                DisplayPath = "Papelera del sistema (todas las unidades)",
                Kind = CategoryKind.RecycleBin,
                RequiresAdmin = false,
                DefaultSelected = false,
                IsSelected = false
            };
            categories.Add(recycleCat);

            return categories;
        }

        private static void AddBrowserCachePaths(List<string> results, string userDataRoot)
        {
            if (!Directory.Exists(userDataRoot))
            {
                return;
            }

            List<string> profileDirs = new List<string>();
            string defaultProfile = Path.Combine(userDataRoot, "Default");
            if (Directory.Exists(defaultProfile))
            {
                profileDirs.Add(defaultProfile);
            }

            try
            {
                string[] subDirs = Directory.GetDirectories(userDataRoot, "Profile *");
                for (int i = 0; i < subDirs.Length; i++)
                {
                    profileDirs.Add(subDirs[i]);
                }
            }
            catch
            {
                // Ignore inaccessible directories
            }

            string[] relativeCacheDirs = new string[]
            {
                @"Cache\Cache_Data",
                @"Code Cache",
                @"GPUCache"
            };

            for (int i = 0; i < profileDirs.Count; i++)
            {
                for (int j = 0; j < relativeCacheDirs.Length; j++)
                {
                    string candidate = Path.Combine(profileDirs[i], relativeCacheDirs[j]);
                    if (Directory.Exists(candidate))
                    {
                        results.Add(candidate);
                    }
                }
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unitIndex = 0;
            while (value >= 1024.0 && unitIndex < units.Length - 1)
            {
                value /= 1024.0;
                unitIndex++;
            }
            if (unitIndex == 0)
            {
                return string.Format("{0:N0} {1}", bytes, units[0]);
            }
            return string.Format("{0:N2} {1}", value, units[unitIndex]);
        }

        public static Task ScanCategoriesAsync(
            IList<CleanupCategory> categories,
            TimeSpan minimumAge,
            IProgress<ScanProgressInfo> progress,
            CancellationToken cancellationToken)
        {
            return Task.Run(delegate
            {
                int total = categories.Count;
                DateTime cutoffUtc = DateTime.UtcNow - minimumAge;

                for (int i = 0; i < total; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    CleanupCategory cat = categories[i];

                    if (progress != null)
                    {
                        progress.Report(new ScanProgressInfo
                        {
                            Percentage = (int)(((double)i / Math.Max(1, total)) * 100.0),
                            Message = string.Format("Analizando: {0}...", cat.Name)
                        });
                    }

                    long totalBytes = 0;
                    int fileCount = 0;
                    int skippedCount = 0;

                    if (cat.Kind == CategoryKind.RecycleBin)
                    {
                        QueryRecycleBin(out totalBytes, out fileCount);
                    }
                    else if (cat.Kind == CategoryKind.MatchingFiles)
                    {
                        for (int p = 0; p < cat.TargetPaths.Count; p++)
                        {
                            ScanMatchingFiles(cat.TargetPaths[p], cat.FilePatterns, minimumAge, cutoffUtc,
                                ref totalBytes, ref fileCount, ref skippedCount, cancellationToken);
                        }
                    }
                    else
                    {
                        for (int p = 0; p < cat.TargetPaths.Count; p++)
                        {
                            ScanDirectorySafe(cat.TargetPaths[p], minimumAge, cutoffUtc,
                                ref totalBytes, ref fileCount, ref skippedCount, cancellationToken);
                        }
                    }

                    cat.SizeBytes = totalBytes;
                    cat.FileCount = fileCount;
                    cat.SkippedCount = skippedCount;

                    if (fileCount == 0 && skippedCount == 0)
                    {
                        cat.StatusText = "Limpio";
                    }
                    else if (skippedCount > 0 && fileCount == 0)
                    {
                        cat.StatusText = string.Format("Requiere permisos ({0} inaccesibles)", skippedCount);
                    }
                    else
                    {
                        cat.StatusText = "Listo para limpiar";
                    }

                    if (progress != null)
                    {
                        progress.Report(new ScanProgressInfo
                        {
                            Percentage = (int)(((double)(i + 1) / Math.Max(1, total)) * 100.0),
                            Message = string.Format("Analizado: {0}", cat.Name),
                            LogLine = string.Format("[Análisis] {0}: {1} ({2:N0} elementos)",
                                cat.Name, FormatBytes(totalBytes), fileCount)
                        });
                    }
                }
            }, cancellationToken);
        }

        public static Task<CleanupSummary> CleanCategoriesAsync(
            IList<CleanupCategory> categories,
            TimeSpan minimumAge,
            IProgress<ScanProgressInfo> progress,
            CancellationToken cancellationToken)
        {
            return Task.Run(delegate
            {
                Stopwatch sw = Stopwatch.StartNew();
                CleanupSummary summary = new CleanupSummary();
                DateTime cutoffUtc = DateTime.UtcNow - minimumAge;

                List<CleanupCategory> selected = new List<CleanupCategory>();
                for (int i = 0; i < categories.Count; i++)
                {
                    if (categories[i].IsSelected)
                    {
                        selected.Add(categories[i]);
                    }
                }

                int total = selected.Count;
                for (int i = 0; i < total; i++)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        summary.WasCancelled = true;
                        break;
                    }

                    CleanupCategory cat = selected[i];
                    long catFreed = 0;
                    int catDeletedFiles = 0;
                    int catDeletedDirs = 0;
                    int catSkipped = 0;

                    if (progress != null)
                    {
                        progress.Report(new ScanProgressInfo
                        {
                            Percentage = (int)(((double)i / Math.Max(1, total)) * 100.0),
                            Message = string.Format("Limpiando: {0}...", cat.Name)
                        });
                    }

                    try
                    {
                        if (cat.Kind == CategoryKind.RecycleBin)
                        {
                            long rbBytes;
                            int rbItems;
                            QueryRecycleBin(out rbBytes, out rbItems);
                            if (rbItems > 0 || rbBytes > 0)
                            {
                                int hr = SHEmptyRecycleBin(IntPtr.Zero, null,
                                    SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
                                if (hr == 0)
                                {
                                    catFreed += rbBytes;
                                    catDeletedFiles += rbItems;
                                }
                                else
                                {
                                    catSkipped += Math.Max(1, rbItems);
                                }
                            }
                        }
                        else if (cat.Kind == CategoryKind.MatchingFiles)
                        {
                            for (int p = 0; p < cat.TargetPaths.Count; p++)
                            {
                                CleanMatchingFiles(cat.TargetPaths[p], cat.FilePatterns, minimumAge, cutoffUtc,
                                    ref catFreed, ref catDeletedFiles, ref catSkipped, cancellationToken);
                            }
                        }
                        else
                        {
                            for (int p = 0; p < cat.TargetPaths.Count; p++)
                            {
                                CleanDirectoryContentsSafe(cat.TargetPaths[p], minimumAge, cutoffUtc,
                                    ref catFreed, ref catDeletedFiles, ref catDeletedDirs, ref catSkipped,
                                    cancellationToken);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        summary.WasCancelled = true;
                    }

                    summary.TotalBytesFreed += catFreed;
                    summary.FilesDeleted += catDeletedFiles;
                    summary.DirectoriesDeleted += catDeletedDirs;
                    summary.ItemsSkipped += catSkipped;

                    string line = string.Format("[Limpieza] {0}: liberados {1} ({2:N0} archivos eliminados, {3:N0} en uso/omitidos)",
                        cat.Name, FormatBytes(catFreed), catDeletedFiles, catSkipped);
                    summary.LogEntries.Add(line);

                    cat.StatusText = catSkipped > 0
                        ? string.Format("Liberados {0} ({1} en uso)", FormatBytes(catFreed), catSkipped)
                        : string.Format("Liberados {0}", FormatBytes(catFreed));

                    // Re-scan just this category so UI reflects remaining size accurately
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        long remBytes = 0;
                        int remFiles = 0;
                        int remSkipped = 0;
                        if (cat.Kind == CategoryKind.RecycleBin)
                        {
                            QueryRecycleBin(out remBytes, out remFiles);
                        }
                        else if (cat.Kind == CategoryKind.MatchingFiles)
                        {
                            for (int p = 0; p < cat.TargetPaths.Count; p++)
                            {
                                ScanMatchingFiles(cat.TargetPaths[p], cat.FilePatterns, minimumAge, cutoffUtc,
                                    ref remBytes, ref remFiles, ref remSkipped, cancellationToken);
                            }
                        }
                        else
                        {
                            for (int p = 0; p < cat.TargetPaths.Count; p++)
                            {
                                ScanDirectorySafe(cat.TargetPaths[p], minimumAge, cutoffUtc,
                                    ref remBytes, ref remFiles, ref remSkipped, cancellationToken);
                            }
                        }
                        cat.SizeBytes = remBytes;
                        cat.FileCount = remFiles;
                    }

                    if (progress != null)
                    {
                        progress.Report(new ScanProgressInfo
                        {
                            Percentage = (int)(((double)(i + 1) / Math.Max(1, total)) * 100.0),
                            Message = string.Format("Completado: {0}", cat.Name),
                            LogLine = line
                        });
                    }
                }

                sw.Stop();
                summary.Elapsed = sw.Elapsed;
                return summary;
            }, cancellationToken);
        }

        private static bool IsReparsePoint(FileSystemInfo info)
        {
            return (info.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
        }

        private static bool MeetsAgeRequirement(FileInfo fi, TimeSpan minimumAge, DateTime cutoffUtc)
        {
            if (minimumAge <= TimeSpan.Zero)
            {
                return true;
            }
            return fi.LastWriteTimeUtc <= cutoffUtc;
        }

        private static void QueryRecycleBin(out long sizeBytes, out int itemCount)
        {
            sizeBytes = 0;
            itemCount = 0;
            try
            {
                SHQUERYRBINFO info = new SHQUERYRBINFO();
                info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                int hr = SHQueryRecycleBin(null, ref info);
                if (hr == 0)
                {
                    sizeBytes = Math.Max(0, info.i64Size);
                    itemCount = info.i64NumItems > int.MaxValue ? int.MaxValue : (int)Math.Max(0, info.i64NumItems);
                }
            }
            catch
            {
                sizeBytes = 0;
                itemCount = 0;
            }
        }

        private static void ScanMatchingFiles(
            string rootPath,
            List<string> patterns,
            TimeSpan minimumAge,
            DateTime cutoffUtc,
            ref long totalBytes,
            ref int fileCount,
            ref int skippedCount,
            CancellationToken token)
        {
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
            {
                return;
            }

            for (int i = 0; i < patterns.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    string[] files = Directory.GetFiles(rootPath, patterns[i], SearchOption.TopDirectoryOnly);
                    for (int f = 0; f < files.Length; f++)
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            FileInfo fi = new FileInfo(files[f]);
                            if (!fi.Exists || IsReparsePoint(fi)) continue;
                            if (!MeetsAgeRequirement(fi, minimumAge, cutoffUtc)) continue;
                            totalBytes += fi.Length;
                            fileCount++;
                        }
                        catch
                        {
                            skippedCount++;
                        }
                    }
                }
                catch
                {
                    skippedCount++;
                }
            }
        }

        private static void ScanDirectorySafe(
            string rootPath,
            TimeSpan minimumAge,
            DateTime cutoffUtc,
            ref long totalBytes,
            ref int fileCount,
            ref int skippedCount,
            CancellationToken token)
        {
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
            {
                return;
            }

            Stack<string> pending = new Stack<string>();
            pending.Push(rootPath);

            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                string currentDir = pending.Pop();

                string[] files = null;
                try
                {
                    files = Directory.GetFiles(currentDir);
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
                            if (!fi.Exists || IsReparsePoint(fi)) continue;
                            if (!MeetsAgeRequirement(fi, minimumAge, cutoffUtc)) continue;
                            totalBytes += fi.Length;
                            fileCount++;
                        }
                        catch
                        {
                            skippedCount++;
                        }
                    }
                }

                string[] subDirs = null;
                try
                {
                    subDirs = Directory.GetDirectories(currentDir);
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
                            if (IsReparsePoint(di))
                            {
                                // Never follow symlinks or directory junctions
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

        private static void CleanMatchingFiles(
            string rootPath,
            List<string> patterns,
            TimeSpan minimumAge,
            DateTime cutoffUtc,
            ref long freedBytes,
            ref int deletedFiles,
            ref int skippedCount,
            CancellationToken token)
        {
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
            {
                return;
            }

            for (int i = 0; i < patterns.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                string[] files;
                try
                {
                    files = Directory.GetFiles(rootPath, patterns[i], SearchOption.TopDirectoryOnly);
                }
                catch
                {
                    skippedCount++;
                    continue;
                }

                for (int f = 0; f < files.Length; f++)
                {
                    token.ThrowIfCancellationRequested();
                    TryDeleteFile(files[f], minimumAge, cutoffUtc, ref freedBytes, ref deletedFiles, ref skippedCount);
                }
            }
        }

        private static void CleanDirectoryContentsSafe(
            string rootPath,
            TimeSpan minimumAge,
            DateTime cutoffUtc,
            ref long freedBytes,
            ref int deletedFiles,
            ref int deletedDirs,
            ref int skippedCount,
            CancellationToken token)
        {
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
            {
                return;
            }

            // Never delete rootPath itself; only delete contents inside rootPath.
            CleanRecursive(rootPath, true, minimumAge, cutoffUtc,
                ref freedBytes, ref deletedFiles, ref deletedDirs, ref skippedCount, token);
        }

        private static void CleanRecursive(
            string dirPath,
            bool isRoot,
            TimeSpan minimumAge,
            DateTime cutoffUtc,
            ref long freedBytes,
            ref int deletedFiles,
            ref int deletedDirs,
            ref int skippedCount,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            string[] files = null;
            try
            {
                files = Directory.GetFiles(dirPath);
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
                    TryDeleteFile(files[i], minimumAge, cutoffUtc, ref freedBytes, ref deletedFiles, ref skippedCount);
                }
            }

            string[] subDirs = null;
            try
            {
                subDirs = Directory.GetDirectories(dirPath);
            }
            catch
            {
                skippedCount++;
            }

            if (subDirs != null)
            {
                for (int i = 0; i < subDirs.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        DirectoryInfo di = new DirectoryInfo(subDirs[i]);
                        if (IsReparsePoint(di))
                        {
                            // Skip symlink/junction safely
                            continue;
                        }
                        CleanRecursive(subDirs[i], false, minimumAge, cutoffUtc,
                            ref freedBytes, ref deletedFiles, ref deletedDirs, ref skippedCount, token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        skippedCount++;
                    }
                }
            }

            if (!isRoot)
            {
                try
                {
                    if (Directory.GetFiles(dirPath).Length == 0 && Directory.GetDirectories(dirPath).Length == 0)
                    {
                        DirectoryInfo di = new DirectoryInfo(dirPath);
                        if ((di.Attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                        {
                            di.Attributes = di.Attributes & ~FileAttributes.ReadOnly;
                        }
                        Directory.Delete(dirPath, false);
                        deletedDirs++;
                    }
                }
                catch
                {
                    // Directory might be in use or still contain skipped files; ignore safely
                }
            }
        }

        private static void TryDeleteFile(
            string filePath,
            TimeSpan minimumAge,
            DateTime cutoffUtc,
            ref long freedBytes,
            ref int deletedFiles,
            ref int skippedCount)
        {
            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (!fi.Exists || IsReparsePoint(fi))
                {
                    return;
                }
                if (!MeetsAgeRequirement(fi, minimumAge, cutoffUtc))
                {
                    return;
                }

                long len = fi.Length;
                if ((fi.Attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                {
                    fi.Attributes = fi.Attributes & ~FileAttributes.ReadOnly;
                }
                fi.Delete();
                freedBytes += len;
                deletedFiles++;
            }
            catch
            {
                skippedCount++;
            }
        }

        /// <summary>
        /// Runs an isolated self-test in a fresh temporary sandbox directory to verify
        /// scanning, age filtering, locked-file skipping, and directory cleanup.
        /// </summary>
        public static bool RunSelfTest(out string report)
        {
            StringBuilder sb = new StringBuilder();
            string sandbox = Path.Combine(Path.GetTempPath(), "LimpiadorTemp_SelfTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(sandbox);
                string subDir = Path.Combine(sandbox, "subcarpeta");
                Directory.CreateDirectory(subDir);

                string oldFile = Path.Combine(sandbox, "viejo.tmp");
                string nestedFile = Path.Combine(subDir, "anidado.tmp");
                string recentFile = Path.Combine(sandbox, "reciente.tmp");
                string lockedFile = Path.Combine(sandbox, "bloqueado.tmp");

                File.WriteAllBytes(oldFile, new byte[4096]);
                File.WriteAllBytes(nestedFile, new byte[2048]);
                File.WriteAllBytes(recentFile, new byte[1024]);
                File.WriteAllBytes(lockedFile, new byte[512]);

                DateTime oldTime = DateTime.UtcNow.AddHours(-5);
                File.SetLastWriteTimeUtc(oldFile, oldTime);
                File.SetLastWriteTimeUtc(nestedFile, oldTime);
                File.SetLastWriteTimeUtc(lockedFile, oldTime);

                CleanupCategory testCat = new CleanupCategory
                {
                    Id = "test",
                    Name = "Prueba aislada",
                    Kind = CategoryKind.DirectoryContents,
                    IsSelected = true
                };
                testCat.TargetPaths.Add(sandbox);
                List<CleanupCategory> list = new List<CleanupCategory>();
                list.Add(testCat);

                // 1. Scan with 1-hour age filter (should find old + nested + locked = 3 files, 6656 bytes, skip recent)
                ScanCategoriesAsync(list, TimeSpan.FromHours(1), null, CancellationToken.None).Wait();
                sb.AppendLine(string.Format("1. Scan (>1h): {0} archivos, {1} bytes (esperado: 3 archivos, 6656 bytes)",
                    testCat.FileCount, testCat.SizeBytes));

                if (testCat.FileCount != 3 || testCat.SizeBytes != 6656)
                {
                    report = sb.ToString();
                    return false;
                }

                // 2. Clean while lockedFile is held open exclusively
                CleanupSummary summary;
                using (FileStream lockStream = new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    summary = CleanCategoriesAsync(list, TimeSpan.FromHours(1), null, CancellationToken.None).Result;
                }

                sb.AppendLine(string.Format("2. Clean (>1h con archivo bloqueado): eliminados={0}, liberados={1}, omitidos={2}, carpetasEliminadas={3}",
                    summary.FilesDeleted, summary.TotalBytesFreed, summary.ItemsSkipped, summary.DirectoriesDeleted));

                bool recentPreserved = File.Exists(recentFile);
                bool lockedPreserved = File.Exists(lockedFile);
                bool oldDeleted = !File.Exists(oldFile);
                bool subDirDeleted = !Directory.Exists(subDir);
                bool rootPreserved = Directory.Exists(sandbox);

                sb.AppendLine(string.Format("3. Verificaciones: recientePreservado={0}, bloqueadoPreservado={1}, viejoEliminado={2}, subcarpetaEliminada={3}, raizPreservada={4}",
                    recentPreserved, lockedPreserved, oldDeleted, subDirDeleted, rootPreserved));

                bool ok = summary.FilesDeleted == 2
                    && summary.TotalBytesFreed == 6144
                    && summary.ItemsSkipped == 1
                    && recentPreserved
                    && lockedPreserved
                    && oldDeleted
                    && subDirDeleted
                    && rootPreserved;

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
                    // Ignore cleanup errors
                }
            }
        }
    }
}
