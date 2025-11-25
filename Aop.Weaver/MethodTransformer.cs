using Mono.Cecil;
using Mono.Cecil.Cil;
using System;
using System.Linq;

namespace Aop.Weaver
{
    /// <summary>
    /// Transforms methods decorated with [Aop.AutoLog] attribute.
    /// Performs the rename-and-wrap pattern:
    /// 1. Renames the original method with a GUID suffix
    /// 2. Creates a public wrapper method with the original name
    /// 3. Injects AutoLogContext infrastructure into the wrapper
    /// 4. Wraps the original method call in ExecuteWithLogging
    /// </summary>
    internal static class MethodTransformer
    {
        /// <summary>
        /// Main transformation method. Injects logging infrastructure around the target method.
        /// </summary>
        /// <param name="method">Method to transform (decorated with [Aop.AutoLog])</param>
        /// <param name="autoLogAttr">The AutoLog attribute containing configuration</param>
        public static void InjectLogging(MethodDefinition method, CustomAttribute autoLogAttr)
        {
            if (!method.HasBody)
                return;

            // Extract attribute configuration
            var customMessage = GetCustomMessage(autoLogAttr);
            var suppressFault = GetSuppressFault(autoLogAttr);
            bool isAsync = TypeAnalyzer.IsTaskType(method.ReturnType);

            var messageTemplate = customMessage ?? "";
            var guid = Guid.NewGuid().ToString("N");
            var originalMethodName = method.Name;
            var renamedMethodName = $"<{originalMethodName}>_{guid}";

            // Step 1: Rename original method (make it private with GUID suffix)
            method.Name = renamedMethodName;
            method.IsPrivate = true;
            method.IsPublic = false;

            // Step 2: Create wrapper method with original public signature
            var wrapperMethod = CreateWrapperMethod(method, originalMethodName);
            method.DeclaringType.Methods.Add(wrapperMethod);

            var processor = wrapperMethod.Body.GetILProcessor();

            // Step 3: Detect variables used in template and capture their types
            var (expressionLocations, usedVariables) = Aop.Runtime.AutoLogHelper.ExtractExpressionLocations(messageTemplate);
            var variableTypes = TypeAnalyzer.CaptureVariableTypes(method, usedVariables);

            // Step 4: Emit IL to build runtime infrastructure
            var dictVar = ILCodeEmitter.EmitCreateTypedDictionary(processor, wrapperMethod, method, usedVariables, variableTypes);
            var expressionLocationsVar = ILCodeEmitter.EmitCreateListOfExpressionLocations(processor, wrapperMethod, method, expressionLocations);
            var contextVar = ILCodeEmitter.EmitCreateAutoLogContext(processor, wrapperMethod, method, messageTemplate, expressionLocationsVar, dictVar, suppressFault);

            // Step 5: Create delegate (closure or direct method reference)
            var delegateInfo = ILCodeEmitter.EmitCreateMethodDelegate(processor, wrapperMethod, method);

            // Step 6: Call context.ExecuteWithLogging(delegate)
            ILCodeEmitter.EmitCallExecuteWithLogging(processor, method, delegateInfo, contextVar, isAsync);

            processor.Emit(OpCodes.Ret);
        }

        /// <summary>
        /// Creates a wrapper method that matches the original method's public signature.
        /// </summary>
        private static MethodDefinition CreateWrapperMethod(MethodDefinition originalMethod, string originalMethodName)
        {
            var wrapperMethod = new MethodDefinition(
                originalMethodName,
                originalMethod.Attributes & ~MethodAttributes.MemberAccessMask | MethodAttributes.Public,
                originalMethod.ReturnType
            );

            // Copy parameters
            foreach (var param in originalMethod.Parameters)
            {
                wrapperMethod.Parameters.Add(new ParameterDefinition(param.Name, param.Attributes, param.ParameterType));
            }

            // Copy generic parameters
            foreach (var genParam in originalMethod.GenericParameters)
            {
                wrapperMethod.GenericParameters.Add(new GenericParameter(genParam.Name, wrapperMethod));
            }

            return wrapperMethod;
        }

        /// <summary>
        /// Extracts the custom message template from AutoLog attribute constructor argument.
        /// Returns null if no message was specified.
        /// </summary>
        private static string GetCustomMessage(CustomAttribute autoLogAttr)
        {
            if (autoLogAttr.HasConstructorArguments && autoLogAttr.ConstructorArguments.Count > 0)
            {
                var arg = autoLogAttr.ConstructorArguments[0];
                if (arg.Type.Name == "String" && arg.Value != null)
                {
                    return arg.Value.ToString();
                }
            }
            return null;
        }

        /// <summary>
        /// Extracts the SuppressFault property from AutoLog attribute.
        /// Returns false if property was not set.
        /// </summary>
        private static bool GetSuppressFault(CustomAttribute autoLogAttr)
        {
            if (autoLogAttr.HasProperties)
            {
                var prop = autoLogAttr.Properties.FirstOrDefault(p => p.Name == "SuppressFault");
                if (prop.Name != null && prop.Argument.Value is bool boolValue)
                {
                    return boolValue;
                }
            }
            return false;
        }
    }
}
