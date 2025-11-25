using Mono.Cecil;
using Mono.Cecil.Cil;
using System;
using System.Linq;

namespace Aop.Weaver
{
    /// <summary>
    /// Builds closure classes for capturing method context (parameters and 'this').
    /// Closure classes are compiler-generated nested types that store captured variables
    /// and provide an invoke method to call the original method.
    /// </summary>
    internal static class ClosureClassBuilder
    {
        /// <summary>
        /// Creates a closure class for capturing method parameters and instance context.
        /// The closure class contains:
        /// - Fields for 'this' (if instance method) and all parameters
        /// - A default constructor
        /// - An invoke method that calls the original (renamed) method
        /// </summary>
        /// <param name="originalMethod">The original method being wrapped</param>
        /// <param name="wrapperMethod">The public wrapper method</param>
        /// <returns>TypeDefinition for the generated closure class</returns>
        public static TypeDefinition CreateClosureClass(MethodDefinition originalMethod, MethodDefinition wrapperMethod)
        {
            // Create nested private sealed class with compiler-generated name
            var closureClass = new TypeDefinition(
                "",
                $"<>c__DisplayClass_{originalMethod.Name}_{Guid.NewGuid().ToString("N").Substring(0, 8)}",
                TypeAttributes.NestedPrivate | TypeAttributes.AutoClass | TypeAttributes.AnsiClass | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
                originalMethod.Module.ImportReference(typeof(object))
            );

            // Mark as compiler-generated to match C# compiler conventions
            var compilerGeneratedAttr = originalMethod.Module.ImportReference(
                typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute).GetConstructor(Type.EmptyTypes));
            closureClass.CustomAttributes.Add(new CustomAttribute(compilerGeneratedAttr));

            // Add fields for captured variables
            AddCaptureFields(closureClass, originalMethod);

            // Add default constructor
            AddConstructor(closureClass, originalMethod);

            // Add invoke method that calls the original method
            AddInvokeMethod(closureClass, originalMethod, wrapperMethod);

            return closureClass;
        }

        /// <summary>
        /// Adds fields to capture 'this' (for instance methods) and all parameters.
        /// </summary>
        private static void AddCaptureFields(TypeDefinition closureClass, MethodDefinition originalMethod)
        {
            // Add 'this' field for instance methods
            if (!originalMethod.IsStatic)
            {
                var thisField = new FieldDefinition("<>__this", FieldAttributes.Public, originalMethod.DeclaringType);
                closureClass.Fields.Add(thisField);
            }

            // Add field for each parameter
            foreach (var param in originalMethod.Parameters)
            {
                var paramField = new FieldDefinition(param.Name, FieldAttributes.Public, param.ParameterType);
                closureClass.Fields.Add(paramField);
            }
        }

        /// <summary>
        /// Adds a default parameterless constructor that calls base object constructor.
        /// </summary>
        private static void AddConstructor(TypeDefinition closureClass, MethodDefinition originalMethod)
        {
            var ctor = new MethodDefinition(
                ".ctor",
                MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
                originalMethod.Module.TypeSystem.Void
            );

            var ctorProcessor = ctor.Body.GetILProcessor();
            ctorProcessor.Emit(OpCodes.Ldarg_0);
            var objectCtor = originalMethod.Module.ImportReference(typeof(object).GetConstructor(Type.EmptyTypes));
            ctorProcessor.Emit(OpCodes.Call, objectCtor);
            ctorProcessor.Emit(OpCodes.Ret);

            closureClass.Methods.Add(ctor);
        }

        /// <summary>
        /// Adds an invoke method that loads captured fields and calls the original method.
        /// Method signature matches the original method's return type.
        /// </summary>
        private static void AddInvokeMethod(TypeDefinition closureClass, MethodDefinition originalMethod, MethodDefinition wrapperMethod)
        {
            var invokeMethod = new MethodDefinition(
                $"<{wrapperMethod.Name}>b__0",
                MethodAttributes.Assembly | MethodAttributes.HideBySig,
                originalMethod.ReturnType
            );

            var invokeProcessor = invokeMethod.Body.GetILProcessor();

            // Load 'this' from field if instance method
            if (!originalMethod.IsStatic)
            {
                invokeProcessor.Emit(OpCodes.Ldarg_0);
                var thisField = closureClass.Fields.First(f => f.Name == "<>__this");
                invokeProcessor.Emit(OpCodes.Ldfld, thisField);
            }

            // Load all parameters from fields
            for (int i = 0; i < originalMethod.Parameters.Count; i++)
            {
                invokeProcessor.Emit(OpCodes.Ldarg_0);
                var paramField = closureClass.Fields.First(f => f.Name == originalMethod.Parameters[i].Name);
                invokeProcessor.Emit(OpCodes.Ldfld, paramField);
            }

            // Call the original (renamed) method
            invokeProcessor.Emit(originalMethod.IsStatic ? OpCodes.Call : OpCodes.Callvirt, originalMethod);
            invokeProcessor.Emit(OpCodes.Ret);

            closureClass.Methods.Add(invokeMethod);
        }
    }
}
