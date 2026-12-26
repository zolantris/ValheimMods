using System;

namespace ValheimVehicles.Services;

public interface IVehicleSailTarget
{
  int DeleteAllSails();
}

public sealed class VehicleSailRemovalResult
{
  public bool Success { get; set; }
  public int DeletedCount { get; set; }
  public string Message { get; set; } = string.Empty;
}

public static class VehicleSailRemovalService
{
  public const string SailDeletionCubeWarning =
    "Warning: Deleting all sails on a vehicle is destructive. Using the Sail Deletion Cube is much safer and less destructive.";

  public static VehicleSailRemovalResult DeleteAllSails(IVehicleSailTarget? target, bool isAdmin)
  {
    if (!isAdmin)
    {
      return new VehicleSailRemovalResult
      {
        Success = false,
        DeletedCount = 0,
        Message = "Error: Admin permissions required to delete all sails."
      };
    }

    if (target == null)
    {
      return new VehicleSailRemovalResult
      {
        Success = false,
        DeletedCount = 0,
        Message = "Error: No target vehicle found."
      };
    }

    var count = Math.Max(0, target.DeleteAllSails());
    return new VehicleSailRemovalResult
    {
      Success = true,
      DeletedCount = count,
      Message = count == 0
        ? "Saved (no sails found on vehicle)"
        : $"Saved (deleted {count} sail(s))"
    };
  }
}
