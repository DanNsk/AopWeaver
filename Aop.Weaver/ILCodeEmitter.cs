using Mono.Cecil;
using Mono.Cecil.Cil;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aop.Weaver
{
    /// <summary>
    /// Handles low-level IL code emission for AutoLog infrastructure.
    /// Emits instructions to create runtime objects: expression location lists,
    /// typed dictionaries, AutoLogContext instances, and delegates.
    /// </summary>
    internal static class ILCodeEmitter
    {
        /// <summary>
        /// Emits IL to create and populate a List&lt;(int pos, int len)&gt; containing
        /// expression locations for template variable substitutions.
        /// Each tuple represents the position and length of an expression in the template string.
        /// </summary>
        /// <returns>VariableDefinition representing the created list</returns>
        public static VariableDefinition EmitCreateListOfExpressionLocations(
            ILProcessor processor,
            MethodDefinition wrapperMethod,
            MethodDefinition method,
            (int pos, int len)[] expressionLocations)
        {
            // Build generic type: List<ValueTuple<int, int>>
            var valueTupleTypeRef = method.Module.ImportReference(typeof(ValueTuple<,>));
            var tupleInstance = new GenericInstanceType(valueTupleTypeRef);
            tupleInstance.GenericArguments.Add(method.Module.TypeSystem.Int32);
            tupleInstance.GenericArguments.Add(method.Module.TypeSystem.Int32);

            var listTypeRef = method.Module.ImportReference(typeof(List<>));
            var listType = new GenericInstanceType(listTypeRef);
            listType.GenericArguments.Add(tupleInstance);

            var listVar = new VariableDefinition(listType);
            wrapperMethod.Body.Variables.Add(listVar);

            // Import constructor and methods using closed generic types for reflection
            var listCtor = method.Module.ImportReference(
                typeof(List<(int, int)>).GetConstructor(Type.EmptyTypes));

            var listAddMethod = method.Module.ImportReference(
                typeof(List<(int, int)>).GetMethod("Add", new[] { typeof((int, int)) }));

            var tupleCtor = method.Module.ImportReference(
                typeof(ValueTuple<int, int>).GetConstructor(new[] { typeof(int), typeof(int) }));

            // Emit: var list = new List<(int, int)>();
            processor.Emit(OpCodes.Newobj, listCtor);
            processor.Emit(OpCodes.Stloc, listVar);

            // Emit: list.Add((pos, len)); for each expression location
            foreach (var (pos, len) in expressionLocations)
            {
                processor.Emit(OpCodes.Ldloc, listVar);
                processor.Emit(OpCodes.Ldc_I4, pos);
                processor.Emit(OpCodes.Ldc_I4, len);
                processor.Emit(OpCodes.Newobj, tupleCtor);
                processor.Emit(OpCodes.Callvirt, listAddMethod);
            }

            return listVar;
        }

        /// <summary>
        /// Emits IL to create Dictionary&lt;string, (Type, object)&gt; with typed tuples.
        /// Includes detected variables from the template and pre-populated runtime variables
        /// (status, result, exception).
        /// </summary>
        /// <returns>VariableDefinition representing the created dictionary</returns>
        public static VariableDefinition EmitCreateTypedDictionary(
            ILProcessor processor,
            MethodDefinition wrapperMethod,
            MethodDefinition originalMethod,
            string[] usedVariables,
            Dictionary<string, TypeReference> variableTypes)
        {
            // Build generic type: Dictionary<string, ValueTuple<Type, object>>
            var valueTupleType = originalMethod.Module.ImportReference(typeof(ValueTuple<,>));
            var tupleInstance = new GenericInstanceType(valueTupleType);
            tupleInstance.GenericArguments.Add(originalMethod.Module.ImportReference(typeof(Type)));
            tupleInstance.GenericArguments.Add(originalMethod.Module.TypeSystem.Object);

            var dictTypeRef = originalMethod.Module.ImportReference(typeof(Dictionary<,>));
            var dictType = new GenericInstanceType(dictTypeRef);
            dictType.GenericArguments.Add(originalMethod.Module.TypeSystem.String);
            dictType.GenericArguments.Add(tupleInstance);

            var dictVar = new VariableDefinition(dictType);
            wrapperMethod.Body.Variables.Add(dictVar);

            // Import dictionary constructor and methods
            var dictCtor = originalMethod.Module.ImportReference(
                typeof(Dictionary<string, (Type, object)>).GetConstructor(Type.EmptyTypes));

            var dictSetItemMethod = originalMethod.Module.ImportReference(
                typeof(Dictionary<string, (Type, object)>).GetMethod("set_Item", [typeof(string), typeof((Type, object))]));

            var tupleCtor = originalMethod.Module.ImportReference(
                typeof(ValueTuple<Type, object>).GetConstructor(new[] { typeof(Type), typeof(object) }));

            var typeofMethod = originalMethod.Module.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle"));

            // Emit: var dict = new Dictionary<string, (Type, object)>();
            processor.Emit(OpCodes.Newobj, dictCtor);
            processor.Emit(OpCodes.Stloc, dictVar);

            // Build lookup dictionaries for efficient searching
            // Static methods can only access static members, instance methods can access both
            var originalDeclaringType = originalMethod.DeclaringType;
            var typeHierarchy = originalDeclaringType.GetTypeHierarchy();

            Dictionary<string, PropertyDefinition> propDefinitionList;
            Dictionary<string, FieldDefinition> fieldDefinitionList;

            if (originalMethod.IsStatic)
            {
                // Static method: only static properties and fields
                propDefinitionList = typeHierarchy
                    .SelectMany(t => t.Properties)
                    .Where(prop => prop.GetMethod != null && prop.GetMethod.IsStatic)
                    .ToDictionary(x => x.Name, x => x, StringComparer.InvariantCultureIgnoreCase);

                fieldDefinitionList = typeHierarchy
                    .SelectMany(t => t.Fields)
                    .Where(f => f.IsStatic)
                    .ToDictionary(x => x.Name, x => x, StringComparer.InvariantCultureIgnoreCase);
            }
            else
            {
                // Instance method: both static and instance properties and fields
                propDefinitionList = typeHierarchy
                    .SelectMany(t => t.Properties)
                    .Where(prop => prop.GetMethod != null)
                    .ToDictionary(x => x.Name, x => x, StringComparer.InvariantCultureIgnoreCase);

                fieldDefinitionList = typeHierarchy
                    .SelectMany(t => t.Fields)
                    .ToDictionary(x => x.Name, x => x, StringComparer.InvariantCultureIgnoreCase);
            }

            var paramDefinitionList = wrapperMethod.Parameters
                .ToDictionary(x => x.Name, x => x, StringComparer.InvariantCultureIgnoreCase);

            // Add detected template variables
            EmitAddTemplateVariables(processor, dictVar, originalMethod, usedVariables,
                originalDeclaringType, paramDefinitionList, propDefinitionList, fieldDefinitionList,
                tupleCtor, dictSetItemMethod, typeofMethod);

            // Add runtime variables (status, result, exception) - skip if already in template
            EmitAddRuntimeVariables(processor, dictVar, originalMethod, usedVariables, tupleCtor, dictSetItemMethod, typeofMethod);

            return dictVar;
        }

        /// <summary>
        /// Emits IL to add template variables (parameters, properties, fields) to the dictionary.
        /// </summary>
        private static void EmitAddTemplateVariables(
            ILProcessor processor,
            VariableDefinition dictVar,
            MethodDefinition originalMethod,
            string[] usedVariables,
            TypeDefinition originalDeclaringType,
            Dictionary<string, ParameterDefinition> paramDefinitionList,
            Dictionary<string, PropertyDefinition> propDefinitionList,
            Dictionary<string, FieldDefinition> fieldDefinitionList,
            MethodReference tupleCtor,
            MethodReference dictSetItemMethod,
            MethodReference typeofMethod)
        {
            foreach (var templateVarName in usedVariables)
            {
                // Handle 'this' reference
                if (templateVarName.Equals("this", StringComparison.OrdinalIgnoreCase) && !originalMethod.IsStatic)
                {
                    var varType = originalDeclaringType;
                    processor.Emit(OpCodes.Ldloc, dictVar);
                    processor.Emit(OpCodes.Ldstr, templateVarName);

                    // Create tuple: (typeof(ThisType), this)
                    processor.Emit(OpCodes.Ldtoken, varType);
                    processor.Emit(OpCodes.Call, typeofMethod);
                    processor.Emit(OpCodes.Ldarg_0);

                    if (varType.IsValueType)
                        processor.Emit(OpCodes.Box, varType);

                    processor.Emit(OpCodes.Newobj, tupleCtor);
                    processor.Emit(OpCodes.Callvirt, dictSetItemMethod);
                }
                // Handle parameters
                else if (paramDefinitionList.TryGetValue(templateVarName, out var param))
                {
                    var varType = param.ParameterType;
                    processor.Emit(OpCodes.Ldloc, dictVar);
                    processor.Emit(OpCodes.Ldstr, templateVarName);

                    // Create tuple: (typeof(ParamType), paramValue)
                    processor.Emit(OpCodes.Ldtoken, varType);
                    processor.Emit(OpCodes.Call, typeofMethod);
                    processor.Emit(OpCodes.Ldarg, param);
                    if (varType.IsValueType)
                        processor.Emit(OpCodes.Box, varType);
                    processor.Emit(OpCodes.Newobj, tupleCtor);

                    processor.Emit(OpCodes.Callvirt, dictSetItemMethod);
                }
                // Handle properties
                else if (propDefinitionList.TryGetValue(templateVarName, out var prop))
                {
                    var varType = prop.PropertyType;
                    processor.Emit(OpCodes.Ldloc, dictVar);
                    processor.Emit(OpCodes.Ldstr, templateVarName);

                    // Create tuple: (typeof(PropType), PropValue)
                    processor.Emit(OpCodes.Ldtoken, varType);
                    processor.Emit(OpCodes.Call, typeofMethod);

                    var propGetter = originalMethod.Module.ImportReference(prop.GetMethod);
                    if (prop.GetMethod.IsStatic)
                    {
                        // Static property: just call the getter
                        processor.Emit(OpCodes.Call, propGetter);
                    }
                    else
                    {
                        // Instance property: load 'this', then call getter
                        processor.Emit(OpCodes.Ldarg_0);
                        processor.Emit(OpCodes.Callvirt, propGetter);
                    }

                    if (varType.IsValueType)
                        processor.Emit(OpCodes.Box, varType);
                    processor.Emit(OpCodes.Newobj, tupleCtor);
                    processor.Emit(OpCodes.Callvirt, dictSetItemMethod);
                }
                // Handle fields
                else if (fieldDefinitionList.TryGetValue(templateVarName, out var field))
                {
                    var varType = field.FieldType;
                    processor.Emit(OpCodes.Ldloc, dictVar);
                    processor.Emit(OpCodes.Ldstr, templateVarName);

                    // Create tuple: (typeof(FieldType), FieldValue)
                    processor.Emit(OpCodes.Ldtoken, varType);
                    processor.Emit(OpCodes.Call, typeofMethod);

                    var fieldRef = originalMethod.Module.ImportReference(field);
                    if (field.IsStatic)
                    {
                        // Static field: use Ldsfld
                        processor.Emit(OpCodes.Ldsfld, fieldRef);
                    }
                    else
                    {
                        // Instance field: load 'this', then Ldfld
                        processor.Emit(OpCodes.Ldarg_0);
                        processor.Emit(OpCodes.Ldfld, fieldRef);
                    }

                    if (varType.IsValueType)
                        processor.Emit(OpCodes.Box, varType);
                    processor.Emit(OpCodes.Newobj, tupleCtor);
                    processor.Emit(OpCodes.Callvirt, dictSetItemMethod);
                }
            }
        }

        /// <summary>
        /// Emits IL to add runtime variables (status, result, exception) to the dictionary.
        /// These are pre-populated with null and updated by AutoLogContext during execution.
        /// Skips variables that are already in the template to avoid duplicate key errors.
        /// </summary>
        private static void EmitAddRuntimeVariables(
            ILProcessor processor,
            VariableDefinition dictVar,
            MethodDefinition originalMethod,
            string[] usedVariables,
            MethodReference tupleCtor,
            MethodReference dictSetItemMethod,
            MethodReference typeofMethod)
        {
            // Add status: (typeof(string), null) - skip if already in template
            
            processor.Emit(OpCodes.Ldloc, dictVar);
            processor.Emit(OpCodes.Ldstr, "status");
            processor.Emit(OpCodes.Ldtoken, originalMethod.Module.ImportReference(typeof(string)));
            processor.Emit(OpCodes.Call, typeofMethod);
            processor.Emit(OpCodes.Ldnull);
            processor.Emit(OpCodes.Newobj, tupleCtor);
            processor.Emit(OpCodes.Callvirt, dictSetItemMethod);
            
            var resultType = TypeAnalyzer.GetResultType(originalMethod);

            processor.Emit(OpCodes.Ldloc, dictVar);
            processor.Emit(OpCodes.Ldstr, "result");
            processor.Emit(OpCodes.Ldtoken, resultType);
            processor.Emit(OpCodes.Call, typeofMethod);
            processor.Emit(OpCodes.Ldnull);
            processor.Emit(OpCodes.Newobj, tupleCtor);
            processor.Emit(OpCodes.Callvirt, dictSetItemMethod);
            
            processor.Emit(OpCodes.Ldloc, dictVar);
            processor.Emit(OpCodes.Ldstr, "exception");
            processor.Emit(OpCodes.Ldtoken, originalMethod.Module.ImportReference(typeof(Exception)));
            processor.Emit(OpCodes.Call, typeofMethod);
            processor.Emit(OpCodes.Ldnull);
            processor.Emit(OpCodes.Newobj, tupleCtor);
            processor.Emit(OpCodes.Callvirt, dictSetItemMethod);
            
        }

        /// <summary>
        /// Emits IL to create an AutoLogContext instance with template, expression locations,
        /// variable dictionary, and fault suppression flag.
        /// </summary>
        /// <returns>VariableDefinition representing the created context</returns>
        public static VariableDefinition EmitCreateAutoLogContext(
            ILProcessor processor,
            MethodDefinition wrapperMethod,
            MethodDefinition originalMethod,
            string messageTemplate,
            VariableDefinition expressionLocationsVar,
            VariableDefinition dictVar,
            bool suppressFault)
        {
            var contextType = originalMethod.Module.ImportReference(typeof(Aop.Runtime.AutoLogContext));
            var contextVar = new VariableDefinition(contextType);
            wrapperMethod.Body.Variables.Add(contextVar);

            var contextCtor = originalMethod.Module.ImportReference(
                typeof(Aop.Runtime.AutoLogContext).GetConstructor(
                    new[] { typeof(string), typeof(IList<(int pos, int len)>), typeof(IDictionary<string, (Type, object)>), typeof(bool) }));

            // Emit: var context = new AutoLogContext(template, expressionLocations, dict, suppressFault);
            processor.Emit(OpCodes.Ldstr, messageTemplate);
            processor.Emit(OpCodes.Ldloc, expressionLocationsVar);
            processor.Emit(OpCodes.Ldloc, dictVar);
            processor.Emit(suppressFault ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            processor.Emit(OpCodes.Newobj, contextCtor);
            processor.Emit(OpCodes.Stloc, contextVar);

            return contextVar;
        }

        /// <summary>
        /// Emits IL to create a closure instance and populate it with captured variables.
        /// Returns delegate information for subsequent use in ExecuteWithLogging call.
        /// </summary>
        /// <returns>Tuple containing closure flag, method reference, and closure variable</returns>
        public static (bool IsClosure, MethodReference Method, VariableDefinition ClosureVar) EmitCreateMethodDelegate(
            ILProcessor processor,
            MethodDefinition wrapperMethod,
            MethodDefinition originalMethod)
        {
            // Create closure if method has parameters or is an instance method
            if (originalMethod.Parameters.Count > 0 || !originalMethod.IsStatic)
            {
                var closureClass = ClosureClassBuilder.CreateClosureClass(originalMethod, wrapperMethod);
                originalMethod.DeclaringType.NestedTypes.Add(closureClass);

                var closureVar = new VariableDefinition(closureClass);
                wrapperMethod.Body.Variables.Add(closureVar);

                // Emit: var closure = new ClosureClass();
                var closureCtor = closureClass.Methods.First(m => m.IsConstructor && !m.IsStatic);
                processor.Emit(OpCodes.Newobj, closureCtor);
                processor.Emit(OpCodes.Stloc, closureVar);

                // Emit: closure.<>__this = this; (if instance method)
                if (!originalMethod.IsStatic)
                {
                    processor.Emit(OpCodes.Ldloc, closureVar);
                    processor.Emit(OpCodes.Ldarg_0);
                    var thisField = closureClass.Fields.First(f => f.Name == "<>__this");
                    processor.Emit(OpCodes.Stfld, thisField);
                }

                // Emit: closure.paramName = paramValue; for each parameter
                for (int i = 0; i < originalMethod.Parameters.Count; i++)
                {
                    processor.Emit(OpCodes.Ldloc, closureVar);
                    processor.Emit(OpCodes.Ldarg, wrapperMethod.Parameters[i]);
                    var paramField = closureClass.Fields.First(f => f.Name == originalMethod.Parameters[i].Name);
                    processor.Emit(OpCodes.Stfld, paramField);
                }

                // Return closure method reference for delegate creation
                var closureMethod = closureClass.Methods.First(m => m.Name.StartsWith("<") && m.Name.Contains(">b__"));
                return (true, closureMethod, closureVar);
            }
            else
            {
                // Simple case: static method with no parameters
                return (false, originalMethod, null);
            }
        }

        /// <summary>
        /// Emits IL to call context.ExecuteWithLogging(delegate).
        /// Handles all 4 delegate types:
        /// - Action (void sync)
        /// - Func&lt;T&gt; (return value sync)
        /// - Func&lt;Task&gt; (void async)
        /// - Func&lt;Task&lt;T&gt;&gt; (return value async)
        /// </summary>
        public static void EmitCallExecuteWithLogging(
            ILProcessor processor,
            MethodDefinition originalMethod,
            (bool IsClosure, MethodReference Method, VariableDefinition ClosureVar) delegateInfo,
            VariableDefinition contextVar,
            bool isAsync)
        {
            if (!isAsync)
            {
                EmitSyncExecuteCall(processor, originalMethod, delegateInfo, contextVar);
            }
            else
            {
                EmitAsyncExecuteCall(processor, originalMethod, delegateInfo, contextVar);
            }
        }

        /// <summary>
        /// Emits synchronous ExecuteWithLogging call (Action or Func&lt;T&gt;).
        /// </summary>
        private static void EmitSyncExecuteCall(
            ILProcessor processor,
            MethodDefinition originalMethod,
            (bool IsClosure, MethodReference Method, VariableDefinition ClosureVar) delegateInfo,
            VariableDefinition contextVar)
        {
            if (originalMethod.ReturnType.FullName == "System.Void")
            {
                // Action delegate
                var executeMethod = originalMethod.Module.ImportReference(
                    typeof(Aop.Runtime.AutoLogContext).GetMethod("ExecuteWithLogging", new[] { typeof(Action) }));

                var actionCtor = originalMethod.Module.ImportReference(typeof(Action).GetConstructors()[0]);

                processor.Emit(OpCodes.Ldloc, contextVar);

                // Create delegate: new Action(closure.Invoke) or new Action(StaticMethod)
                if (delegateInfo.IsClosure)
                {
                    processor.Emit(OpCodes.Ldloc, delegateInfo.ClosureVar);
                    processor.Emit(OpCodes.Ldftn, delegateInfo.Method);
                    processor.Emit(OpCodes.Newobj, actionCtor);
                }
                else
                {
                    processor.Emit(OpCodes.Ldnull);
                    processor.Emit(OpCodes.Ldftn, delegateInfo.Method);
                    processor.Emit(OpCodes.Newobj, actionCtor);
                }

                processor.Emit(OpCodes.Callvirt, executeMethod);
            }
            else
            {
                // Func<T> delegate
                var executeMethodGeneric = typeof(Aop.Runtime.AutoLogContext).GetMethods()
                    .First(m => m.Name == "ExecuteWithLogging" &&
                                m.IsGenericMethodDefinition &&
                                m.GetParameters()[0].ParameterType.Name.StartsWith("Func"));

                var genericExecuteMethod = new GenericInstanceMethod(originalMethod.Module.ImportReference(executeMethodGeneric));
                genericExecuteMethod.GenericArguments.Add(originalMethod.ReturnType);

                var funcTypeRef = originalMethod.Module.ImportReference(typeof(Func<>));
                var funcType = new GenericInstanceType(funcTypeRef);
                funcType.GenericArguments.Add(originalMethod.ReturnType);

                var funcCtor = new MethodReference(".ctor", originalMethod.Module.TypeSystem.Void, funcType)
                {
                    HasThis = true,
                    Parameters = {
                        new ParameterDefinition(originalMethod.Module.TypeSystem.Object),
                        new ParameterDefinition(originalMethod.Module.TypeSystem.IntPtr)
                    }
                };

                processor.Emit(OpCodes.Ldloc, contextVar);

                if (delegateInfo.IsClosure)
                {
                    processor.Emit(OpCodes.Ldloc, delegateInfo.ClosureVar);
                    processor.Emit(OpCodes.Ldftn, delegateInfo.Method);
                    processor.Emit(OpCodes.Newobj, funcCtor);
                }
                else
                {
                    processor.Emit(OpCodes.Ldnull);
                    processor.Emit(OpCodes.Ldftn, delegateInfo.Method);
                    processor.Emit(OpCodes.Newobj, funcCtor);
                }

                processor.Emit(OpCodes.Callvirt, genericExecuteMethod);
            }
        }

        /// <summary>
        /// Emits asynchronous ExecuteWithLoggingAsync call (Func&lt;Task&gt; or Func&lt;Task&lt;T&gt;&gt;).
        /// </summary>
        private static void EmitAsyncExecuteCall(
            ILProcessor processor,
            MethodDefinition originalMethod,
            (bool IsClosure, MethodReference Method, VariableDefinition ClosureVar) delegateInfo,
            VariableDefinition contextVar)
        {
            bool isGenericTask = originalMethod.ReturnType.FullName.StartsWith("System.Threading.Tasks.Task`1");

            if (isGenericTask)
            {
                // Func<Task<T>> delegate
                var taskGenericType = ((GenericInstanceType)originalMethod.ReturnType).GenericArguments[0];

                var executeMethodGeneric = typeof(Aop.Runtime.AutoLogContext).GetMethods()
                    .First(m => m.Name == "ExecuteWithLoggingAsync" &&
                                m.IsGenericMethodDefinition &&
                                m.GetParameters()[0].ParameterType.Name.StartsWith("Func"));

                var genericExecuteMethod = new GenericInstanceMethod(originalMethod.Module.ImportReference(executeMethodGeneric));
                genericExecuteMethod.GenericArguments.Add(taskGenericType);

                var funcTypeRef = originalMethod.Module.ImportReference(typeof(Func<>));
                var funcType = new GenericInstanceType(funcTypeRef);
                funcType.GenericArguments.Add(originalMethod.ReturnType);

                var funcCtor = new MethodReference(".ctor", originalMethod.Module.TypeSystem.Void, funcType)
                {
                    HasThis = true,
                    Parameters = {
                        new ParameterDefinition(originalMethod.Module.TypeSystem.Object),
                        new ParameterDefinition(originalMethod.Module.TypeSystem.IntPtr)
                    }
                };

                processor.Emit(OpCodes.Ldloc, contextVar);

                if (delegateInfo.IsClosure)
                {
                    processor.Emit(OpCodes.Ldloc, delegateInfo.ClosureVar);
                    processor.Emit(OpCodes.Ldftn, delegateInfo.Method);
                    processor.Emit(OpCodes.Newobj, funcCtor);
                }
                else
                {
                    processor.Emit(OpCodes.Ldnull);
                    processor.Emit(OpCodes.Ldftn, delegateInfo.Method);
                    processor.Emit(OpCodes.Newobj, funcCtor);
                }

                processor.Emit(OpCodes.Callvirt, genericExecuteMethod);
            }
            else
            {
                // Func<Task> delegate
                var executeMethod = originalMethod.Module.ImportReference(
                    typeof(Aop.Runtime.AutoLogContext).GetMethod("ExecuteWithLoggingAsync",
                        new[] { typeof(Func<System.Threading.Tasks.Task>) }));

                var funcTypeRef = originalMethod.Module.ImportReference(typeof(Func<>));
                var funcType = new GenericInstanceType(funcTypeRef);
                funcType.GenericArguments.Add(originalMethod.ReturnType);

                var funcCtor = new MethodReference(".ctor", originalMethod.Module.TypeSystem.Void, funcType)
                {
                    HasThis = true,
                    Parameters = {
                        new ParameterDefinition(originalMethod.Module.TypeSystem.Object),
                        new ParameterDefinition(originalMethod.Module.TypeSystem.IntPtr)
                    }
                };

                processor.Emit(OpCodes.Ldloc, contextVar);

                if (delegateInfo.IsClosure)
                {
                    processor.Emit(OpCodes.Ldloc, delegateInfo.ClosureVar);
                    processor.Emit(OpCodes.Ldftn, delegateInfo.Method);
                    processor.Emit(OpCodes.Newobj, funcCtor);
                }
                else
                {
                    processor.Emit(OpCodes.Ldnull);
                    processor.Emit(OpCodes.Ldftn, delegateInfo.Method);
                    processor.Emit(OpCodes.Newobj, funcCtor);
                }

                processor.Emit(OpCodes.Callvirt, executeMethod);
            }
        }
    }
}
