using System;
using Eldritch.Core;
using NUnit.Framework;

namespace Eldritch.Tests.Core;

[TestFixture]
public class ValheimPathfindingTests
{
  [Test]
  public void PathfindingAgentType_ContainsExpectedValheimAgentIds()
  {
    var values = (PathfindingAgentType[])Enum.GetValues(typeof(PathfindingAgentType));

    Assert.That(values, Has.Length.EqualTo(13));
    Assert.That((int)PathfindingAgentType.Humanoid, Is.EqualTo(1));
    Assert.That((int)PathfindingAgentType.TrollSize, Is.EqualTo(2));
    Assert.That((int)PathfindingAgentType.HugeSize, Is.EqualTo(3));
    Assert.That((int)PathfindingAgentType.HorseSize, Is.EqualTo(4));
    Assert.That((int)PathfindingAgentType.HumanoidNoSwim, Is.EqualTo(5));
    Assert.That((int)PathfindingAgentType.HumanoidAvoidWater, Is.EqualTo(6));
    Assert.That((int)PathfindingAgentType.Fish, Is.EqualTo(7));
    Assert.That((int)PathfindingAgentType.HumanoidBig, Is.EqualTo(8));
    Assert.That((int)PathfindingAgentType.BigFish, Is.EqualTo(9));
    Assert.That((int)PathfindingAgentType.GoblinBruteSize, Is.EqualTo(10));
    Assert.That((int)PathfindingAgentType.HumanoidBigNoSwim, Is.EqualTo(11));
    Assert.That((int)PathfindingAgentType.Abomination, Is.EqualTo(12));
    Assert.That((int)PathfindingAgentType.SeekerQueen, Is.EqualTo(13));
  }

  [Test]
  public void ValheimPathfinding_NonEditorBuild_IsInstantiableEmptyStub()
  {
    // In non-UNITY_EDITOR builds (Eldritch.Core.dll), ValheimPathfinding.cs compiles
    // only the empty placeholder class under #if !UNITY_EDITOR.
    var instance = new ValheimPathfinding();
    Assert.That(instance, Is.Not.Null);
    Assert.That(instance, Is.InstanceOf<ValheimPathfinding>());
  }
}
