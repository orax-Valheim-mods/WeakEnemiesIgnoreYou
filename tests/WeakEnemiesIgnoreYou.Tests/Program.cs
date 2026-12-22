namespace WeakEnemiesIgnoreYou.Tests;

internal static class Program
{
    private const string DefaultGameAssembly =
        @"A:\Steam\steamapps\common\Valheim\valheim_Data\Managed\assembly_valheim.dll";

    private const string DefaultProfile =
        @"C:\Users\a\AppData\Roaming\com.kesomannen.gale\valheim\profiles\dev";

    public static int Main(string[] args)
    {
        string gameAssembly = GetArgument(args, "--game-assembly") ?? DefaultGameAssembly;
        string modDll = GetArgument(args, "--mod-dll") ?? FindDefaultModDll();
        string profile = GetArgument(args, "--profile") ?? DefaultProfile;

        string dumpType = GetArgument(args, "--dump-type");
        if (dumpType != null)
        {
            DumpType(gameAssembly, dumpType);
            return 0;
        }

        if (args.Contains("--list-types"))
        {
            using AssemblyMetadata assembly = new AssemblyMetadata(gameAssembly);
            foreach (string name in assembly.AllTypeNames().OrderBy(name => name))
                Console.WriteLine(name);
            return 0;
        }

        string findMember = GetArgument(args, "--find-member");
        if (findMember != null)
        {
            using AssemblyMetadata assembly = new AssemblyMetadata(gameAssembly);
            foreach (string line in assembly.FindMemberReferences(findMember))
                Console.WriteLine(line);
            return 0;
        }

        string findMethod = GetArgument(args, "--find-method");
        if (findMethod != null)
        {
            using AssemblyMetadata assembly = new AssemblyMetadata(gameAssembly);
            foreach (string typeName in assembly.AllTypeNames().OrderBy(name => name))
            {
                foreach (MethodData method in assembly.GetType(typeName).Methods)
                {
                    if (method.Name == findMethod)
                        Console.WriteLine($"{typeName}: {method}");
                }
            }
            return 0;
        }

        string dumpIlType = GetArgument(args, "--il-type");
        string dumpIlMethod = GetArgument(args, "--il-method");
        if (dumpIlType != null && dumpIlMethod != null)
        {
            string parameterText = GetArgument(args, "--il-params");
            int parameterCount = parameterText != null ? int.Parse(parameterText) : -1;
            using AssemblyMetadata assembly = new AssemblyMetadata(gameAssembly);
            foreach (
                IlInstruction instruction in assembly.DecodeIl(
                    dumpIlType,
                    dumpIlMethod,
                    parameterCount
                )
            )
                Console.WriteLine(
                    $"IL_{instruction.Offset:X4}: {instruction.OpCode} {instruction.Operand}"
                );
            return 0;
        }

        if (args.Contains("--refs-asm"))
        {
            using AssemblyMetadata assembly = new AssemblyMetadata(gameAssembly);
            foreach (AssemblyReferenceData reference in assembly.GetAssemblyReferences())
                Console.WriteLine(
                    $"{reference.Name}, Version={reference.Version}, Culture={reference.Culture}, Token={reference.PublicKeyToken}"
                );
            return 0;
        }

        string refsType = GetArgument(args, "--refs");
        if (refsType != null)
        {
            int refsIndex = Array.IndexOf(args, "--refs");
            DumpRefs(gameAssembly, refsType, args[refsIndex + 2], int.Parse(args[refsIndex + 3]));
            return 0;
        }

        Console.WriteLine($"Game assembly: {gameAssembly}");
        Console.WriteLine($"Mod DLL:       {modDll}");
        Console.WriteLine($"Profile:       {profile}");
        Console.WriteLine();

        GearRulesTests.Run();

        if (!File.Exists(gameAssembly))
        {
            Check.True("game assembly exists", false, $"missing file: {gameAssembly}");
        }
        else if (!File.Exists(modDll))
        {
            Check.True("mod DLL exists", false, $"missing file: {modDll}");
        }
        else
        {
            PatchVerificationTests.Run(gameAssembly, modDll);
            DiagnosticVerificationTests.Run(gameAssembly, modDll);
            CommandVerificationTests.Run(gameAssembly, modDll);
            RetaliationEquivalenceTests.Run(gameAssembly, modDll);
            ProfileVerificationTests.Run(profile, modDll, gameAssembly);
        }

        return Check.Finish();
    }

    private static void DumpRefs(
        string gameAssemblyPath,
        string typeName,
        string methodName,
        int parameterCount
    )
    {
        using AssemblyMetadata game = new AssemblyMetadata(gameAssemblyPath);
        foreach (var op in game.FindReferenceOps(typeName, methodName, parameterCount))
            Console.WriteLine($"{op.Op, -10} {op.DeclaringType}.{op.Member}");
    }

    private static void DumpType(string gameAssemblyPath, string typeName)
    {
        using AssemblyMetadata game = new AssemblyMetadata(gameAssemblyPath);
        TypeData type = game.GetType(typeName);
        Console.WriteLine($"type {type.FullName} : {type.BaseType} [{type.Attributes}]");
        foreach (PluginAttributeData plugin in game.GetAllBepInPluginAttributes())
        {
            if (plugin.TypeName == typeName)
                Console.WriteLine(
                    $"  BepInPlugin GUID={plugin.Guid} Name={plugin.Name} Version={plugin.Version}"
                );
        }
        foreach (FieldData field in type.Fields)
            Console.WriteLine($"  field {field.Type} {field.Name}");
        foreach (MethodData method in type.Methods)
            Console.WriteLine($"  method {method}");
    }

    private static string FindDefaultModDll()
    {
        DirectoryInfo directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && directory != null; i++)
        {
            string candidate = Path.Combine(
                directory.FullName,
                "WeakEnemiesIgnoreYou",
                "bin",
                "Debug",
                "net48",
                "WeakEnemiesIgnoreYou.dll"
            );
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }
        return "<WeakEnemiesIgnoreYou/bin/Debug/net48/WeakEnemiesIgnoreYou.dll not found>";
    }

    private static string GetArgument(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name)
                return args[i + 1];
        }
        return null;
    }
}
