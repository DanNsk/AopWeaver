using Mono.Cecil;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Aop.Weaver
{
    /// <summary>
    /// IL Weaver for AutoLog attribute.
    /// Post-compilation tool that modifies compiled assemblies to inject logging infrastructure.
    ///
    /// Architecture:
    /// - Program.cs: Entry point and assembly orchestration
    /// - MethodTransformer.cs: High-level method transformation logic
    /// - ILCodeEmitter.cs: Low-level IL instruction emission
    /// - ClosureClassBuilder.cs: Closure class generation for capturing context
    /// - TypeAnalyzer.cs: Type inspection and analysis
    /// - CecilExtensions.cs: Mono.Cecil helper extensions
    ///
    /// Process flow:
    /// 1. Load assembly with Mono.Cecil
    /// 2. Find all methods decorated with [Aop.AutoLog]
    /// 3. For each method, apply rename-and-wrap transformation
    /// 4. Generate IL to create AutoLogContext and wrap method execution
    /// 5. Save modified assembly back to disk
    /// </summary>
    internal class Program
    {
        /// <summary>
        /// Entry point. Expects assembly path as first argument.
        /// </summary>
        static void Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.WriteLine("Usage: Aop.Weaver <assembly-path>");
                Console.WriteLine();
                Console.WriteLine("This tool performs post-compilation IL weaving to inject AutoLog infrastructure.");
                Console.WriteLine("It should be invoked automatically by the build process via MSBuild target.");
                return;
            }

            string assemblyPath = args[0];

            if (!File.Exists(assemblyPath))
            {
                Console.WriteLine($"Assembly not found: {assemblyPath}");
                Environment.Exit(1);
                return;
            }

            try
            {
                ProcessAssembly(assemblyPath);
                Console.WriteLine($"Successfully processed: {assemblyPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error processing assembly: {ex.Message}");
                Console.WriteLine(ex.StackTrace);
                Environment.Exit(1);
            }
        }

        /// <summary>
        /// Loads assembly, finds methods with [Aop.AutoLog], transforms them, and saves the result.
        /// Uses read-write mode to modify the assembly in-place.
        /// </summary>
        static void ProcessAssembly(string assemblyPath)
        {
            var readerParams = new ReaderParameters
            {
                ReadWrite = true,
                ReadSymbols = true  // Preserve PDB symbols for debugging
            };

            using (var module = ModuleDefinition.ReadModule(assemblyPath, readerParams))
            {
                bool modified = false;
                var methodsToProcess = new List<(MethodDefinition Method, CustomAttribute Attribute)>();

                // Scan all types and methods for [Aop.AutoLog] attribute
                foreach (var type in module.Types)
                {
                    foreach (var method in type.Methods.ToList())
                    {
                        if (method.HasCustomAttributes)
                        {
                            var autoLogAttr = method.CustomAttributes.FirstOrDefault(
                                a => a.AttributeType.Name == "AutoLogAttribute");

                            if (autoLogAttr != null)
                            {
                                methodsToProcess.Add((method, autoLogAttr));
                            }
                        }
                    }
                }

                // Transform each method
                foreach (var (method, attr) in methodsToProcess)
                {
                    MethodTransformer.InjectLogging(method, attr);
                    modified = true;
                }

                // Write modified assembly back to disk
                if (modified)
                {
                    var writerParams = new WriterParameters
                    {
                        WriteSymbols = true  // Update PDB with new IL
                    };
                    module.Write(writerParams);
                }
            }
        }
    }
}
