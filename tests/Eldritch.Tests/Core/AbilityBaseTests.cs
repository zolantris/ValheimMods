using System.Collections;
using Eldritch.Core;
using Eldritch.Core.Abilities;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using AbilitiesIAbilityManager = Eldritch.Core.Abilities.IAbilityManager;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class AbilityBaseTests
{
  private sealed class DummyHost : MonoBehaviour
  {
  }

  private sealed class TestAbility : AbilityBase
  {
    public int UpdateCount { get; private set; }
    public object[]? LastArgs { get; private set; }

    public MonoBehaviour BoundMono => Mono;
    public IXenoAI BoundAI => AI;
    public IMovementController BoundMovement => Movement;
    public AbilitiesIAbilityManager BoundAbilityManager => AbilityManager;
    public IXenoAnimationController BoundAnim => Anim;

    public override void UpdateAbility()
    {
      UpdateCount++;
    }

    public override void OnAbilityRequest(params object[] args)
    {
      LastArgs = args;
    }

    public void StartLongRoutine()
    {
      coroutineHandle.Start(WaitForever());
    }

    private static IEnumerator WaitForever()
    {
      while (true)
      {
        yield return null;
      }
    }
  }

  private EldritchCoreTestScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.ability_base");
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  [Test]
  public void Bind_StoresAllDependenciesAndCreatesCoroutineHandle()
  {
    var hostGo = new GameObject("ability_host");
    var host = hostGo.AddComponent<DummyHost>();
    var ai = Substitute.For<IXenoAI>();
    var movement = Substitute.For<IMovementController>();
    var manager = Substitute.For<AbilitiesIAbilityManager>();
    var anim = Substitute.For<IXenoAnimationController>();

    var ability = new TestAbility();
    ability.Bind(host, ai, movement, manager, anim);

    Assert.That(ability.BoundMono, Is.SameAs(host));
    Assert.That(ability.BoundAI, Is.SameAs(ai));
    Assert.That(ability.BoundMovement, Is.SameAs(movement));
    Assert.That(ability.BoundAbilityManager, Is.SameAs(manager));
    Assert.That(ability.BoundAnim, Is.SameAs(anim));
    Assert.That(ability.coroutineHandle, Is.Not.Null);
    Assert.That(ability.coroutineHandle.GetOwner(), Is.SameAs(host));
    Assert.That(ability.coroutineHandle.IsRunning, Is.False);
  }

  [Test]
  public void Unbind_StopsRunningCoroutineAndClearsDependencies()
  {
    var hostGo = new GameObject("ability_host");
    var host = hostGo.AddComponent<DummyHost>();
    var ability = new TestAbility();
    ability.Bind(
      host,
      Substitute.For<IXenoAI>(),
      Substitute.For<IMovementController>(),
      Substitute.For<AbilitiesIAbilityManager>(),
      Substitute.For<IXenoAnimationController>());

    ability.StartLongRoutine();
    Assert.That(ability.coroutineHandle.IsRunning, Is.True);

    ability.Unbind();

    Assert.That(ability.coroutineHandle.IsRunning, Is.False);
    Assert.That(ability.BoundMono, Is.Null);
    Assert.That(ability.BoundAI, Is.Null);
    Assert.That(ability.BoundMovement, Is.Null);
    Assert.That(ability.BoundAbilityManager, Is.Null);
    Assert.That(ability.BoundAnim, Is.Null);
  }

  [Test]
  public void Unbind_BeforeBind_DoesNotThrow()
  {
    var ability = new TestAbility();
    Assert.DoesNotThrow(() => ability.Unbind());
    Assert.That(ability.coroutineHandle, Is.Null);
  }

  [Test]
  public void AbstractHooks_DispatchOnSubclass()
  {
    var ability = new TestAbility();
    ability.UpdateAbility();
    ability.OnAbilityRequest("tail", 2);

    Assert.That(ability.UpdateCount, Is.EqualTo(1));
    Assert.That(ability.LastArgs, Is.EqualTo(new object[] { "tail", 2 }));
  }

  [Test]
  public void Bind_WithCoreIAbilityManager_StoresReferencesAndCoroutineHandle()
  {
    var hostGo = new GameObject("ability_host_core");
    var host = hostGo.AddComponent<DummyHost>();
    var ability = new TestAbility();
    var ai = Substitute.For<IXenoAI>();
    var movement = Substitute.For<IMovementController>();
    var coreManager = Substitute.For<Eldritch.Core.IAbilityManager>();
    var anim = Substitute.For<IXenoAnimationController>();

    ability.Bind(host, ai, movement, coreManager, anim);

    Assert.That(ability.BoundMono, Is.SameAs(host));
    Assert.That(ability.BoundAI, Is.SameAs(ai));
    Assert.That(ability.BoundMovement, Is.SameAs(movement));
    Assert.That(ability.BoundAnim, Is.SameAs(anim));
    Assert.That(ability.coroutineHandle, Is.Not.Null);
  }
}
