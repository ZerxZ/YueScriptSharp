; Unshipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
YUE001 | YueScriptSharp | Error | Exported type must be declared partial
YUE002 | YueScriptSharp | Error | Duplicate exported script member name
YUE003 | YueScriptSharp | Error | Generic types and ref structs are not supported for script export or table mapping
YUE004 | YueScriptSharp | Error | YueFromTable type must be a non-static partial class or struct
YUE005 | YueScriptSharp | Error | Invalid YueRange attribute bounds or target type
YUE006 | YueScriptSharp | Error | Duplicate or incompatible YueMetamethod declaration
