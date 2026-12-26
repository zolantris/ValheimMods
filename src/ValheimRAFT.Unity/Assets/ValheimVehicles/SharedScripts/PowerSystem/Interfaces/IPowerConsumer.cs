// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace PowerSystem.Interfaces
{
  public interface IPowerConsumer : IPowerNode
  {
    bool IsDemanding { get; }
    bool IsPowerDenied { get; }
    float RequestedPower(float deltaTime);
    void ApplyPower(float joules, float deltaTime);
    void SetActive(bool val);
  }
}