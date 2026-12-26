using System;
using UnityEngine;
namespace Zolantris.ModUtils
{
  public static class RuntimeEnv
  {
    public static Func<UnityEngine.Rendering.GraphicsDeviceType>? GraphicsDeviceTypeProvider;

    public static bool IsHeadlessServer()
    {
      var deviceType = GraphicsDeviceTypeProvider != null
        ? GraphicsDeviceTypeProvider()
        : SystemInfo.graphicsDeviceType;
      return deviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;
    }
  }
}