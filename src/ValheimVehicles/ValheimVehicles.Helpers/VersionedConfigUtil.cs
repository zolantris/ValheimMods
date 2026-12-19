using ValheimVehicles.Compat;
namespace ValheimVehicles.Helpers;

public class VersionedConfigUtil
{
  private static string _minorVersionKey = "";
  private static string _majorVersionKey = "";

  public static string GetDynamicMajorVersionKey()
  {
    if (_majorVersionKey != string.Empty)
    {
      return _majorVersionKey;
    }

    var parsedVersion = System.Version.Parse(ValheimRAFT_API.GetPluginVersion());
    _majorVersionKey = $"{parsedVersion.Major}.x.x";
    return _majorVersionKey;
  }

  public static string GetDynamicMinorVersionKey()
  {
    if (_minorVersionKey != string.Empty)
    {
      return _minorVersionKey;
    }

    var parsedVersion = System.Version.Parse(ValheimRAFT_API.GetPluginVersion());
    _minorVersionKey = $"{parsedVersion.Major}.{parsedVersion.Minor}.x";
    return _minorVersionKey;
  }
}