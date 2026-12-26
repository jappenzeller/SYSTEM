// Polyfill: C# records and init-only setters (the generated SpacetimeDB tagged enums, e.g.
// DeviceTarget) need this type, which Unity's .NET profile doesn't define.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
