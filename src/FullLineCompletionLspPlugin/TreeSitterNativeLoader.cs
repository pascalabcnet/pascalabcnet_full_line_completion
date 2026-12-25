using System.Reflection;
using System.Runtime.InteropServices;
using PascalABCNet.TreeSitter;
using TreeSitter;
using NativeLibraryApi = System.Runtime.InteropServices.NativeLibrary;

namespace FullLineCompletionLspPlugin
{
    /// <summary>
    /// Загружает нативные библиотеки tree-sitter (пакет PascalABCNet.TreeSitter).
    /// Плагин загружается в процесс LSP-сервера из отдельного каталога
    /// (--plugins-dir), поэтому DllImportResolver ищет нативки рядом со сборкой
    /// плагина, а не только в AppContext.BaseDirectory сервера.
    /// </summary>
    internal static class TreeSitterNativeLoader
    {
        private const string CoreLibraryName = "tree-sitter";

        private static readonly object SyncRoot = new();
        private static bool resolverRegistered;

        public static Language LoadLanguage()
        {
            EnsureResolver();
            // Пакетный PascalAbcnetLanguage.Load() ищет библиотеку грамматики
            // только в AppContext.BaseDirectory сервера; при загрузке плагина из
            // --plugins-dir передаём ему абсолютный путь к найденной нативке.
            string? libraryPath = FindNativeLibrary(PascalAbcnetLanguage.LibraryName);
            return libraryPath is not null
                ? new Language(libraryPath, PascalAbcnetLanguage.FunctionName)
                : PascalAbcnetLanguage.Load();
        }

        private static string? FindNativeLibrary(string libraryName)
        {
            string rid = GetNativeRid();
            string? pluginDir = Path.GetDirectoryName(typeof(TreeSitterNativeLoader).Assembly.Location);
            foreach (string? dir in new[] { pluginDir, AppContext.BaseDirectory })
            {
                if (string.IsNullOrEmpty(dir))
                    continue;

                foreach (string searchDir in new[] { dir, Path.Combine(dir, "runtimes", rid, "native") })
                {
                    foreach (string fileName in GetLibraryFileNames(libraryName))
                    {
                        string path = Path.Combine(searchDir, fileName);
                        if (File.Exists(path))
                            return path;
                    }
                }
            }

            return null;
        }

        private static void EnsureResolver()
        {
            if (resolverRegistered)
                return;

            lock (SyncRoot)
            {
                if (resolverRegistered)
                    return;

                try
                {
                    NativeLibraryApi.SetDllImportResolver(
                        typeof(Language).Assembly, ResolveNativeLibrary);
                }
                catch (InvalidOperationException)
                {
                    // Резолвер для сборки tree-sitter уже зарегистрирован.
                }

                resolverRegistered = true;
            }
        }

        private static IntPtr ResolveNativeLibrary(
            string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (libraryName != PascalAbcnetLanguage.LibraryName && libraryName != CoreLibraryName)
                return IntPtr.Zero;

            string rid = GetNativeRid();
            string? pluginDir = Path.GetDirectoryName(typeof(TreeSitterNativeLoader).Assembly.Location);
            string? assemblyDir = Path.GetDirectoryName(assembly.Location);
            foreach (string? dir in new[] { pluginDir, assemblyDir, AppContext.BaseDirectory })
            {
                if (string.IsNullOrEmpty(dir))
                    continue;

                if (TryLoadNative(dir, libraryName, out var handle)
                    || TryLoadNative(Path.Combine(dir, "runtimes", rid, "native"), libraryName, out handle))
                    return handle;
            }

            return IntPtr.Zero;
        }

        private static bool TryLoadNative(string directory, string libraryName, out IntPtr handle)
        {
            // Сначала ядро tree-sitter: от него зависит библиотека грамматики.
            if (libraryName == PascalAbcnetLanguage.LibraryName)
                TryLoadNativeFile(directory, CoreLibraryName, out _);

            return TryLoadNativeFile(directory, libraryName, out handle);
        }

        private static bool TryLoadNativeFile(string directory, string libraryName, out IntPtr handle)
        {
            foreach (string fileName in GetLibraryFileNames(libraryName))
            {
                string path = Path.Combine(directory, fileName);
                if (File.Exists(path) && NativeLibraryApi.TryLoad(path, out handle))
                    return true;
            }

            handle = IntPtr.Zero;
            return false;
        }

        private static IEnumerable<string> GetLibraryFileNames(string libraryName)
        {
            if (OperatingSystem.IsWindows())
            {
                yield return libraryName + ".dll";
            }
            else if (OperatingSystem.IsMacOS())
            {
                yield return "lib" + libraryName + ".dylib";
                yield return libraryName + ".dylib";
            }
            else
            {
                yield return "lib" + libraryName + ".so";
                yield return libraryName + ".so";
            }
        }

        private static string GetNativeRid()
        {
            string architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
            if (OperatingSystem.IsWindows())
                return "win-" + architecture;
            if (OperatingSystem.IsMacOS())
                return "osx-" + architecture;
            return "linux-" + architecture;
        }
    }
}
