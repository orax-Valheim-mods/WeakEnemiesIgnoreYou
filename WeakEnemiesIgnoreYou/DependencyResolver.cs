using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Resolves NCalc and its managed dependencies embedded as resources in the
/// plugin DLL, with a fallback to DLLs placed next to the plugin or in the
/// BepInEx plugin/scripts folders. BepInEx loads Script Engine plugins from
/// memory and its default resolver does not search those folders, so the
/// plugin registers its own AssemblyResolve handlers.
/// </summary>
internal static class DependencyResolver
{
    private const string EmbeddedResourcePrefix = "WeakEnemiesIgnoreYou.Dependencies.";
    private static readonly List<string> SearchDirectories = new List<string>();
    private static bool _installed;

    public static void Install(string pluginName)
    {
        if (_installed)
            return;
        _installed = true;

        AddDirectory(GetAssemblyDirectory());

        string scriptsRoot = Paths.BepInExRootPath;
        if (!string.IsNullOrEmpty(scriptsRoot))
        {
            AddDirectory(Path.Combine(scriptsRoot, "scripts", pluginName));
            AddDirectory(Path.Combine(scriptsRoot, "plugins", pluginName));
            AddDirectory(Path.Combine(scriptsRoot, "plugins"));
        }

        string pluginPath = Paths.PluginPath;
        if (!string.IsNullOrEmpty(pluginPath))
        {
            AddDirectory(Path.Combine(pluginPath, pluginName));
            AddDirectory(pluginPath);
        }

        AppDomain.CurrentDomain.AssemblyResolve += ResolveFromEmbeddedResources;
        AppDomain.CurrentDomain.AssemblyResolve += ResolveFromPluginDirectory;
    }

    private static string GetAssemblyDirectory()
    {
        try
        {
            string location = typeof(DependencyResolver).Assembly.Location;
            return string.IsNullOrEmpty(location) ? null : Path.GetDirectoryName(location);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static void AddDirectory(string directory)
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return;

        string fullPath = Path.GetFullPath(directory);
        foreach (string existing in SearchDirectories)
        {
            if (string.Equals(existing, fullPath, StringComparison.OrdinalIgnoreCase))
                return;
        }
        SearchDirectories.Add(fullPath);
    }

    private static Assembly ResolveFromEmbeddedResources(object sender, ResolveEventArgs args)
    {
        string simpleName;
        try
        {
            simpleName = new AssemblyName(args.Name).Name;
        }
        catch (Exception)
        {
            return null;
        }
        if (string.IsNullOrEmpty(simpleName))
            return null;

        Assembly assembly = typeof(DependencyResolver).Assembly;
        string resourceName = EmbeddedResourcePrefix + simpleName + ".dll";
        using (Stream stream = assembly.GetManifestResourceStream(resourceName))
        {
            if (stream == null)
                return null;
            byte[] data = new byte[stream.Length];
            int offset = 0;
            while (offset < data.Length)
            {
                int read = stream.Read(data, offset, data.Length - offset);
                if (read <= 0)
                    return null;
                offset += read;
            }
            return Assembly.Load(data);
        }
    }

    private static Assembly ResolveFromPluginDirectory(object sender, ResolveEventArgs args)
    {
        string simpleName;
        try
        {
            simpleName = new AssemblyName(args.Name).Name;
        }
        catch (Exception)
        {
            return null;
        }
        if (string.IsNullOrEmpty(simpleName))
            return null;

        foreach (string directory in SearchDirectories)
        {
            string candidate = Path.Combine(directory, simpleName + ".dll");
            if (!File.Exists(candidate))
                continue;
            try
            {
                return Assembly.LoadFrom(candidate);
            }
            catch (Exception)
            {
                return null;
            }
        }
        return null;
    }
}
