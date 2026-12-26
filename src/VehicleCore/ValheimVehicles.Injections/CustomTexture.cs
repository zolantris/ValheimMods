using UnityEngine;

namespace ValheimVehicles.Injections;

public class CustomTexture
{
  private Texture _texture = null!;
  private Texture _normal = null!;

  public Texture Texture
  {
    get => _texture;
    set => _texture = value;
  }

  public Texture Normal
  {
    get => _normal;
    set => _normal = value;
  }

  public int Index { get; internal set; } = 0;
}