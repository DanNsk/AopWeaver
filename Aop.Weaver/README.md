# DiCodeGenerators.ILWeaver

Post-compilation IL weaving tool for the AutoLog attribute system.

## Overview

This tool modifies compiled .NET assemblies to inject logging infrastructure around methods decorated with `[AutoLog]`. It uses Mono.Cecil to read, modify, and write IL code.

## Architecture

The weaver is organized into focused components:

### Program.cs
**Entry point and assembly orchestration**
- Validates command-line arguments
- Loads assemblies using Mono.Cecil
- Discovers methods with `[AutoLog]` attribute
- Coordinates the transformation process
- Saves modified assemblies back to disk

### MethodTransformer.cs
**High-level method transformation logic**
- Implements the rename-and-wrap pattern:
  1. Renames original method with GUID suffix (makes it private)
  2. Creates public wrapper method with original name
  3. Orchestrates IL emission to inject logging infrastructure
- Extracts attribute configuration (message template, SuppressFault)
- Calls IL emission components to build runtime infrastructure

### ILCodeEmitter.cs
**Low-level IL instruction emission**
- `EmitCreateListOfExpressionLocations`: Creates `List<(int pos, int len)>` containing expression positions
- `EmitCreateTypedDictionary`: Creates `Dictionary<string, (Type, object)>` with template variables
- `EmitCreateAutoLogContext`: Instantiates AutoLogContext with template and variables
- `EmitCreateMethodDelegate`: Creates closure or direct method reference
- `EmitCallExecuteWithLogging`: Emits call to appropriate ExecuteWithLogging overload (Action/Func/Task variants)

### ClosureClassBuilder.cs
**Closure class generation**
- Creates compiler-generated nested classes to capture method context
- Adds fields for 'this' (instance methods) and all parameters
- Generates invoke method that calls the original method with captured values
- Marks classes with `[CompilerGenerated]` attribute

### TypeAnalyzer.cs
**Type inspection and analysis**
- `CaptureVariableTypes`: Maps variable names from template to Cecil TypeReference
- Searches through parameters, properties, and fields (including base classes)
- `GetResultType`: Extracts result type from methods (handles Task<T>, void, etc.)
- `IsTaskType`: Identifies async methods

### CecilExtensions.cs
**Mono.Cecil helper extensions**
- `GetTypeHierarchy`: Walks type inheritance chain to find inherited members
- Provides clean API for common Cecil operations

## Transformation Process

Given a method like:
```csharp
[AutoLog("Processing {name} with status {status}")]
public void ProcessData(string name)
{
    // method body
}
```

The weaver transforms it to:
```csharp
// Original method renamed and made private
private void <ProcessData>_abc123(string name)
{
    // original method body unchanged
}

// New public wrapper with logging
public void ProcessData(string name)
{
    // Create expression locations list
    var expressionLocations = new List<(int, int)> { (11, 6), (29, 8) };

    // Create variable dictionary with types
    var dict = new Dictionary<string, (Type, object)>
    {
        ["name"] = (typeof(string), name),
        ["status"] = (typeof(string), null),
        ["result"] = (typeof(object), null),
        ["exception"] = (typeof(Exception), null)
    };

    // Create logging context
    var context = new AutoLogContext(
        "Processing {name} with status {status}",
        expressionLocations,
        dict,
        suppressFault: false
    );

    // Create closure to capture parameters
    var closure = new <>c__DisplayClass_ProcessData { name = name };

    // Execute with logging
    context.ExecuteWithLogging(new Action(closure.<ProcessData>_abc123));
}
```

## Template Expression Parsing

The weaver uses `AutoLogHelper.ExtractExpressionLocations()` at compile-time to:
1. Parse template string using state machine
2. Handle escaped braces (`{{` → `{`, `}}` → `}`)
3. Validate expressions with DynamicExpresso
4. Extract variable names and their positions
5. Return `(pos, len)[]` array marking expression locations

## Runtime Compilation

At runtime, `AutoLogContext`:
1. Receives template + expression locations + typed dictionary
2. Uses `AutoLogHelper.CompileTemplate()` to build fully-compiled delegate
3. Extracts expression trees from DynamicExpresso lambdas
4. Inlines them directly into StringBuilder building expression
5. Caches compiled template by (template text + variable types)

Result: Zero runtime interpretation overhead - entire template rendering compiles to pure IL.

## Build Integration

The weaver runs automatically during build via MSBuild target in `DiCodeGenerators.Services.csproj`:

```xml
<Target Name="RunILWeaver" AfterTargets="AfterBuild">
  <Exec Command="&quot;$(SolutionDir)DiCodeGenerators.ILWeaver\bin\$(Configuration)\net8.0\DiCodeGenerators.ILWeaver.exe&quot; &quot;$(TargetPath)&quot;" />
</Target>
```

## Debugging

To debug IL weaving:
1. Uncomment `Debugger.Launch()` in `MethodTransformer.InjectLogging()`
2. Build the solution
3. Debugger will attach when weaver runs
4. Step through transformation process

Use ILSpy or dnSpy to inspect generated IL.

## Technical Details

### Generic Type Construction
When working with generic types in Cecil:
- Import open generic definition (`List<>`, not `List<int>`)
- Create `GenericInstanceType`
- Add generic arguments
- Use closed generic types for reflection (`typeof(List<int>).GetConstructor()`)

### Closure vs Direct Method Reference
- Methods with parameters or instance methods → closure class
- Static methods with no parameters → direct method reference
- Closures capture context at wrapper execution time

### Delegate Type Selection
- Void sync → `Action`
- Return value sync → `Func<T>`
- Void async → `Func<Task>`
- Return value async → `Func<Task<T>>`

## Error Handling

The weaver includes comprehensive error handling:
- Missing assemblies → exit code 1
- IL weaving errors → print exception and stack trace
- Invalid attribute configuration → skip method transformation
- Type resolution failures → gracefully handle missing base types

## Future Enhancements

Potential improvements:
- Support for ref/out parameters
- Async state machine integration
- Custom logger injection
- Conditional compilation based on build configuration
- Performance metrics and diagnostics
