using NUnit.Framework;
using NUnity;
using UnityEngine;

namespace NUnity.Tests;

[TestFixture]
[NonParallelizable]
public class UnityMathAndHierarchyModuleTests
{
    private UnityTestHarness _harness = null!;
    private UnityMathAndHierarchyModule _module = null!;

    [SetUp]
    public void SetUp()
    {
        _harness = new UnityTestHarness();
        _module = new UnityMathAndHierarchyModule();
        _harness.UseModule(_module);
    }

    [TearDown]
    public void TearDown()
    {
        _harness.Dispose();
    }

    [Test]
    public void TransformRoot_WalksToTopmostAncestor()
    {
        var root = new GameObject("Root");
        var mid = new GameObject("Mid");
        var leaf = new GameObject("Leaf");

        mid.transform.SetParent(root.transform, false);
        leaf.transform.SetParent(mid.transform, false);

        Assert.Multiple(() =>
        {
            Assert.That(root.transform.root, Is.SameAs(root.transform));
            Assert.That(mid.transform.root, Is.SameAs(root.transform));
            Assert.That(leaf.transform.root, Is.SameAs(root.transform));
        });

        // Second UseModule call is an idempotent no-op.
        _harness.UseModule(_module);
        Assert.That(leaf.transform.root, Is.SameAs(root.transform));

        // lossyScale multiplies LocalScale down the hierarchy.
        root.transform.localScale = new Vector3(2f, 3f, 4f);
        mid.transform.localScale = new Vector3(0.5f, 2f, 1f);
        leaf.transform.localScale = new Vector3(3f, 1f, 0.5f);
        Assert.That(root.transform.lossyScale, Is.EqualTo(new Vector3(2f, 3f, 4f)));
        Assert.That(leaf.transform.lossyScale, Is.EqualTo(new Vector3(3f, 6f, 2f)));
    }

    [Test]
    public void QuaternionMath_Euler_Slerp_LookRotation_And_EulerAngles()
    {
        var qVec = Quaternion.Euler(new Vector3(90f, 0f, 0f));
        var qFloats = Quaternion.Euler(0f, 90f, 0f);
        var qZero = new Quaternion(0f, 0f, 0f, 0f);

        Assert.Multiple(() =>
        {
            Assert.That(Quaternion.Angle(Quaternion.identity, qVec), Is.EqualTo(90f).Within(0.01f));
            Assert.That(Quaternion.Angle(Quaternion.identity, qFloats), Is.EqualTo(90f).Within(0.01f));
            Assert.That(qVec.eulerAngles.x, Is.EqualTo(90f).Within(0.1f));
            Assert.That(qFloats.eulerAngles.y, Is.EqualTo(90f).Within(0.1f));
            Assert.That(qZero.eulerAngles, Is.EqualTo(Vector3.zero));
        });

        var negativeYaw = Quaternion.Euler(0f, -45f, 0f);
        Assert.That(negativeYaw.eulerAngles.y, Is.EqualTo(315f).Within(0.1f));

        var slerped = Quaternion.Slerp(Quaternion.identity, qFloats, 0.5f);
        Assert.That(Quaternion.Angle(Quaternion.identity, slerped), Is.EqualTo(45f).Within(0.1f));

        // Slerp handles zero-length input quaternions safely.
        var slerpedZero = Quaternion.Slerp(qZero, qZero, 0.5f);
        Assert.That(Quaternion.Angle(Quaternion.identity, slerpedZero), Is.EqualTo(0f).Within(0.1f));

        // SlerpUnclamped extrapolates beyond [0, 1] and supports RotateTowards.
        var extrapolated = Quaternion.SlerpUnclamped(Quaternion.identity, qFloats, 1.5f);
        Assert.That(Quaternion.Angle(Quaternion.identity, extrapolated), Is.EqualTo(135f).Within(0.5f));
        var stepped = Quaternion.RotateTowards(Quaternion.identity, qFloats, 30f);
        Assert.That(Quaternion.Angle(Quaternion.identity, stepped), Is.EqualTo(30f).Within(0.5f));

        // Bounds.ClosestPoint clamps coordinates to the AABB.
        var bounds = new Bounds(Vector3.zero, new Vector3(2f, 4f, 6f));
        Assert.That(bounds.ClosestPoint(new Vector3(5f, -10f, 1f)), Is.EqualTo(new Vector3(1f, -2f, 1f)));
        Assert.That(bounds.ClosestPoint(new Vector3(0.5f, 0.5f, -0.5f)), Is.EqualTo(new Vector3(0.5f, 0.5f, -0.5f)));

        // LookRotation handles normal, zero forward, zero up, and collinear up vectors.
        var lookRight = Quaternion.LookRotation(Vector3.right, Vector3.up);
        Assert.That(Quaternion.Angle(lookRight, Quaternion.Euler(0f, 90f, 0f)), Is.LessThan(0.5f));
        Assert.That(Quaternion.LookRotation(Vector3.zero, Vector3.up), Is.EqualTo(Quaternion.identity));
        Assert.That(Quaternion.Angle(Quaternion.LookRotation(Vector3.right, Vector3.zero), lookRight), Is.LessThan(0.5f));
        Assert.That(Quaternion.LookRotation(Vector3.up, Vector3.up).w, Is.Not.NaN);
        Assert.That(Quaternion.LookRotation(Vector3.right, Vector3.right).w, Is.Not.NaN);

        // Inverse handles normal rotations and zero-length quaternions safely.
        var inv90 = Quaternion.Inverse(qFloats);
        Assert.That(Quaternion.Angle(qFloats * inv90, Quaternion.identity), Is.LessThan(0.1f));
        Assert.That(Quaternion.Inverse(qZero), Is.EqualTo(Quaternion.identity));
    }
}
