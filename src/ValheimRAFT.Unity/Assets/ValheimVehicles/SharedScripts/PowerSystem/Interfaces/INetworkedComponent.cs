// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace PowerSystem.Interfaces
{
  public interface INetworkedComponent
  {
    void UpdateNetworkedData();
    void SyncNetworkedData();
  }
}