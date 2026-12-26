using System.Reflection;
using Eldritch.Core;
using NUnit.Framework;
using UnityEngine;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class SleepAnimationTests
{
  private sealed class DummyHost : MonoBehaviour
  {
  }

  private EldritchCoreTestScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.sleep_animation");
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  [Test]
  public void SetupAndSleepCycle_RotatesNeckBetweenAnglesAndReversesDirection()
  {
    var go = new GameObject("xeno");
    var host = go.AddComponent<DummyHost>();
    var neckGo = new GameObject("neck");
    neckGo.transform.SetParent(go.transform, false);

    var anim = new SleepAnimation
    {
      angleA = new Vector3(0f, -45f, 45f),
      angleB = new Vector3(0f, 45f, 60f),
      speed = 1f
    };
    anim.Setup(host, neckGo.transform);
    anim.SetIsSleeping(true);

    anim.StartTurningHead();
    // Calling StartTurningHead while running should be a no-op
    anim.StartTurningHead();

    // Advance one frame + LateUpdate so WaitForEndOfFrame resumes
    _scope.Unity.StepUpdate(0.5f);
    _scope.Unity.StepLateUpdate();

    var midEuler = neckGo.transform.localRotation.eulerAngles;
    var expectedMid = Quaternion.Euler(Vector3.Lerp(anim.angleA, anim.angleB, 0.5f)).eulerAngles;
    Assert.That(Quaternion.Angle(neckGo.transform.localRotation, Quaternion.Euler(expectedMid)), Is.LessThan(0.5f),
      $"Expected midpoint rotation near {expectedMid} but got {midEuler}");

    // Advance past t > 1f so it flips direction back toward angleA
    _scope.Unity.StepUpdate(0.6f);
    _scope.Unity.StepLateUpdate();

    Assert.That(EldritchCoreTestScope.GetField<bool>(anim, "toB"), Is.False);
    Assert.That(EldritchCoreTestScope.GetField<float>(anim, "t"), Is.EqualTo(0f).Within(1e-5f));
    Assert.That(Quaternion.Angle(neckGo.transform.localRotation, Quaternion.Euler(anim.angleB)), Is.LessThan(0.5f));

    // Advance along reverse leg (angleB -> angleA)
    _scope.Unity.StepUpdate(0.5f);
    _scope.Unity.StepLateUpdate();
    var expectedReturnMid = Quaternion.Euler(Vector3.Lerp(anim.angleB, anim.angleA, 0.5f));
    Assert.That(Quaternion.Angle(neckGo.transform.localRotation, expectedReturnMid), Is.LessThan(0.5f));

    anim.StopTurningHead();
    Assert.That(EldritchCoreTestScope.GetField<bool>(anim, "IsSleeping"), Is.False);

    // Calling StopTurningHead again when stopped should be a no-op
    Assert.DoesNotThrow(() => anim.StopTurningHead());
  }

  [Test]
  public void MoveHeadLeftRight_WhenNotSleeping_ExitsImmediatelyWithoutRotating()
  {
    var go = new GameObject("xeno");
    var host = go.AddComponent<DummyHost>();
    var neckGo = new GameObject("neck");
    var initialRot = Quaternion.Euler(10f, 20f, 30f);
    neckGo.transform.localRotation = initialRot;

    var anim = new SleepAnimation();
    anim.Setup(host, neckGo.transform);
    anim.SetIsSleeping(false);

    anim.StartTurningHead();
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepLateUpdate();

    Assert.That(Quaternion.Angle(neckGo.transform.localRotation, initialRot), Is.LessThan(1e-3f));
  }

  [Test]
  public void UninitializedHelpers_ExitSafelyWhenNotSetup()
  {
    var anim = new SleepAnimation();
    var routineMethod = typeof(SleepAnimation).GetMethod("MoveHeadLeftRight", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var lateUpdateMethod = typeof(SleepAnimation).GetMethod("LateUpdate_MoveHeadAround", BindingFlags.Instance | BindingFlags.NonPublic)!;

    var enumerator = (System.Collections.IEnumerator)routineMethod.Invoke(anim, null)!;
    Assert.That(enumerator.MoveNext(), Is.False);
    Assert.DoesNotThrow(() => lateUpdateMethod.Invoke(anim, null));
  }
}
