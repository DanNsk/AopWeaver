# Aop.Weaver

A lightweight, extensible AOP (Aspect-Oriented Programming) framework for .NET using IL weaving with Mono.Cecil. Currently implements method logging with the `AutoLog` aspect, with architecture designed for easy extension with additional aspects.

## Features

### Current Aspects

#### AutoLog
Automatic method entry/exit logging with parameter and result capture:
- **Parameter Logging**: Capture method parameters with custom formatting expressions
- **Result Logging**: Log method return values
- **Exception Handling**: Optional exception suppression with `SuppressFault`
- **Async Support**: Full support for `async`/`await` methods and `Task<T>` return types
- **Instance & Static Methods**: Works with both instance and static methods
- **Closure Support**: Properly handles lambda expressions and closures

## Quick Start

### 1. Add Attributes to Your Code

```csharp
using Aop;

public class MyService
{
    [Aop.AutoLog("Processing {data}")]
    public void ProcessData(string data)
    {
        // Your code here
    }

    [Aop.AutoLog("Fetching user {userId}, result={result}")]
    public async Task<User> GetUserAsync(int userId)
    {
        // Your async code here
    }

    [Aop.AutoLog("Risky operation - exception: {exception?.Message ?? \"none\"}", SuppressFault = true)]
    public void RiskyOperation()
    {
        throw new Exception("This will be caught and logged");
        // Method returns normally, exception suppressed
    }
}
```

### 2. Configure Build Target

Add to your `.csproj` file:

```xml
<ItemGroup>
  <ProjectReference Include="..\Aop.Attributes\Aop.Attributes.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="true" />
  <ProjectReference Include="..\Aop.Runtime\Aop.Runtime.csproj" />
</ItemGroup>

<Target Name="RunILWeaver" AfterTargets="AfterBuild">
  <Exec Command="dotnet run --project &quot;$(MSBuildProjectDirectory)\..\Aop.Weaver\Aop.Weaver.csproj&quot; &quot;$(TargetPath)&quot;" />
</Target>
```

### 3. Build Your Project

The IL weaver runs automatically after build, injecting logging code into methods marked with `[Aop.AutoLog]`.

## AutoLog Expression Syntax

The `AutoLog` message supports dynamic expressions using `{...}` syntax:

### Available Variables

- **Method Parameters**: Use parameter names directly: `{userId}`, `{data}`
- **Return Value**: `{result}` - available in completion log
- **Exception**: `{exception}` - available when exceptions occur
- **Instance Fields/Properties**: `{this.propertyName}`, `{fieldName}`
- **DateTime**: `{DateTime.Now}`, `{DateTime.UtcNow}`
- **Nested Properties**: `{user.Name}`, `{config.Database.ConnectionString}`
- **Null Coalescing**: `{exception?.Message ?? "none"}`
- **Method Calls**: `{DateTime.Now.ToString("HH:mm:ss")}`

### Examples

```csharp
// Simple parameter logging
[Aop.AutoLog("User login: {username}")]
public void Login(string username, string password) { }

// Multiple parameters with formatting
[Aop.AutoLog("Query: {sql} with timeout={timeoutSeconds}s")]
public DataTable ExecuteQuery(string sql, int timeoutSeconds) { }

// Return value capture
[Aop.AutoLog("Calculate total price: items={items.Count}, total={result}")]
public decimal CalculateTotal(List<Item> items) { }

// Exception handling
[Aop.AutoLog("Operation failed: {exception?.Message ?? \"success\"}")]
public void ProcessBatch() { }

// Instance members
[Aop.AutoLog("{status} Processing order #{orderId}")]
public class OrderProcessor
{
    private string status = "ACTIVE";

    public void Process(int orderId) { }
}

// Complex expressions
[Aop.AutoLog("Starting at {DateTime.Now:yyyy-MM-dd HH:mm:ss}")]
public async Task LongRunningTask() { }
```

## SuppressFault Feature

When `SuppressFault = true`, exceptions are caught and logged, then the method returns gracefully:

```csharp
// Void methods: return normally
[Aop.AutoLog(SuppressFault = true)]
public void VoidMethod()
{
    throw new Exception("Suppressed");
    // Returns without throwing
}

// Value types: return default(T)
[Aop.AutoLog(SuppressFault = true)]
public int GetValue()
{
    throw new Exception("Suppressed");
    // Returns 0
}

// Reference types: return null
[Aop.AutoLog(SuppressFault = true)]
public string GetData()
{
    throw new Exception("Suppressed");
    // Returns null
}

// Task methods: return completed task
[Aop.AutoLog(SuppressFault = true)]
public async Task ProcessAsync()
{
    throw new Exception("Suppressed");
    // Returns Task.CompletedTask
}

// Task<T>: return Task.FromResult(default(T))
[Aop.AutoLog(SuppressFault = true)]
public async Task<int> ComputeAsync()
{
    throw new Exception("Suppressed");
    // Returns Task.FromResult(0)
}
```

## Project Structure

```
Aop.Weaver/
├── Aop.Weaver/              # IL weaving tool (Mono.Cecil based)
│   ├── Program.cs           # Entry point and assembly processing
│   ├── MethodTransformer.cs # Method IL transformation orchestration
│   ├── ILCodeEmitter.cs     # IL code generation for logging
│   ├── ClosureClassBuilder.cs # Closure handling for lambdas
│   ├── TypeAnalyzer.cs      # Type analysis utilities
│   └── CecilExtensions.cs   # Helper extensions
├── Aop.Runtime/             # Runtime support library
│   ├── AutoLogContext.cs    # Execution context tracking
│   └── AutoLogHelper.cs     # Dynamic expression evaluation
├── Aop.Attributes/          # Aspect attributes
│   └── AutoLogAttribute.cs  # AutoLog aspect definition
├── Aop.TestServices/        # Example services
└── Aop.ConsoleApp/          # Demo application
```

## How It Works

### 1. Attribute Decoration
Mark methods with aspect attributes (e.g., `[Aop.AutoLog]`):

```csharp
[Aop.AutoLog("Processing {data}")]
public void Process(string data)
{
    Console.WriteLine($"Processing: {data}");
}
```

### 2. IL Weaving (Post-Build)
After compilation, the weaver injects code around the original method body:

```csharp
// Transformed to (conceptually):
public void Process(string data)
{
    var context = AutoLogContext.Start();
    try
    {
        Console.WriteLine("Starting Processing {data}");
        // Original method body
        Console.WriteLine($"Processing: {data}");
        Console.WriteLine("Completed Processing {data}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Failed Processing {data} - {ex.Message}");
        throw; // or suppress if SuppressFault=true
    }
    finally
    {
        AutoLogContext.End();
    }
}
```

### 3. Expression Evaluation
At runtime, `AutoLogHelper` evaluates expressions in log messages using DynamicExpresso:

```csharp
// "Processing {data}" -> "Processing CustomerData123"
var message = AutoLogHelper.Evaluate(
    "Processing {data}",
    new { data = "CustomerData123" }
);
```

## Extending with New Aspects

The framework is designed for easy extension. To add a new aspect:

### 1. Create Attribute

```csharp
namespace Aop
{
    [AttributeUsage(AttributeTargets.Method)]
    public class CacheAttribute : Attribute
    {
        public int DurationSeconds { get; set; }
    }
}
```

### 2. Add Detection in MethodTransformer

```csharp
var cacheAttr = method.CustomAttributes
    .FirstOrDefault(a => a.AttributeType.Name == "CacheAttribute");

if (cacheAttr != null)
{
    ProcessCacheAttribute(method, cacheAttr);
}
```

### 3. Implement IL Injection

Create a method in `ILCodeEmitter` or new class to emit cache check/store logic.

## Requirements

- **.NET 8.0** or later
- **Mono.Cecil 0.11.6** (for IL weaving)
- **DynamicExpresso.Core 2.19.2** (for expression evaluation)

## Building

```bash
dotnet build Aop.Weaver.sln
```

## Running Tests

```bash
dotnet run --project Aop.ConsoleApp/Aop.ConsoleApp.csproj
```

## Output Example

```
Starting AutoLog Demo...

=== Testing Static Method with AutoLog ===

Starting FormatLogEntry(level=INFO, msg=This is a test message)
Completed FormatLogEntry(level=INFO, msg=This is a test message)
INFOThis is a test message

=== Testing Async Method with AutoLog ===

AAAA Starting ProcessDataAsync(Sample async data) at 23:41:27
AAAA Completed ProcessDataAsync(Sample async data) at 23:41:27
Processed: Sample async data

=== Testing SuppressFault Feature ===

-- Testing void method with exception (should be suppressed) --
Starting ThrowingVoidMethod - exception: none
Failed ThrowingVoidMethod - exception: This exception should be suppressed
Void method completed without throwing
```

## Limitations

- **Expressions** are evaluated at runtime using DynamicExpresso (performance overhead)
- **Generic methods** with complex constraints may need special handling
- **Inline assembly** or `extern` methods cannot be woven
- **Obfuscated assemblies** are not supported

## Future Aspects (Planned)

- `[Aop.Cache]` - Method result caching
- `[Aop.Retry]` - Automatic retry with exponential backoff
- `[Aop.Transaction]` - Automatic transaction management
- `[Aop.Authorize]` - Authorization checks
- `[Aop.Validate]` - Parameter validation
- `[Aop.PerformanceLog]` - Performance monitoring

## License

MIT License - feel free to use in commercial and open-source projects.

## Contributing

Contributions welcome! Areas for improvement:
- Additional aspects (caching, retry, validation, etc.)
- Performance optimizations
- Better error messages
- Support for more complex expression scenarios
- Integration with popular logging frameworks (Serilog, NLog, etc.)

## Acknowledgments

- **Mono.Cecil** - Excellent IL manipulation library
- **DynamicExpresso** - Fast expression evaluation
- Inspired by PostSharp, Fody, and AspectJ
