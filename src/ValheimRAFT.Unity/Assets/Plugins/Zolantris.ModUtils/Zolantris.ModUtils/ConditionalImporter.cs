using System;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
namespace Zolantris.ModUtils.ModIntegrations
{
  public interface IModIntegrationApi
  {
    public void RunIntegration();
  }

  public static class ConditionalImporter
  {
    public static bool ImportConditionally(string modGuid, string targetClass)
    {
      var _parentType = string.IsNullOrWhiteSpace(targetClass) ? null : Type.GetType(targetClass);

      if (_parentType != null)
      {
        // Parent class exists, you can safely use it
        LoggerProvider.LogDebug(
          $"Conditional {modGuid} found. {targetClass} will now run");
        var conditionalClass =
          Activator.CreateInstance(_parentType) as IModIntegrationApi;
        conditionalClass?.RunIntegration();
        return true;
      }

      else
      {
        LoggerProvider.LogDebug(
          $"Conditional {modGuid} not found. Exiting");
        return false;
      }
    }
  }
}