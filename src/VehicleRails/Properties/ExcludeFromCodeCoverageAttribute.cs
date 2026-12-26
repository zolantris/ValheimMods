using System;

namespace System.Diagnostics.CodeAnalysis;

[AttributeUsage(AttributeTargets.All)]
internal sealed class ExcludeFromCodeCoverageAttribute : Attribute
{
  public string? Justification { get; set; }
}
