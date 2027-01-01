using NUnit.Framework;
using NUnity;
using UnityEngine;

namespace NUnity.Tests;

[TestFixture]
[NonParallelizable]
public class UnityMeshHarnessModuleTests
{
    private UnityTestHarness _harness = null!;
    private UnityRenderingHarnessModule _rendering = null!;
    private UnityMeshHarnessModule _meshModule = null!;

    [SetUp]
    public void SetUp()
    {
        _harness = new UnityTestHarness();
        _rendering = new UnityRenderingHarnessModule();
        _meshModule = new UnityMeshHarnessModule();
        _harness.UseModule(_rendering);
        _harness.UseModule(_meshModule);
    }

    [TearDown]
    public void TearDown()
    {
        _harness.Dispose();
    }

    [Test]
    public void MeshMeshFilterAndMaterialPropertyBlock_TrackStateHeadlessly()
    {
        var mesh = new Mesh();
        var verts = new[] { Vector3.zero, Vector3.right * 2f, Vector3.up * 2f };
        var tris = new[] { 0, 1, 2 };
        var norms = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
        var uvs = new[] { Vector2.zero, Vector2.right, Vector2.up };

        mesh.vertices = verts;
        mesh.triangles = tris;
        mesh.normals = norms;
        mesh.uv = uvs;
        mesh.RecalculateBounds();

        Assert.Multiple(() =>
        {
            Assert.That(mesh.vertices, Is.EqualTo(verts));
            Assert.That(mesh.triangles, Is.EqualTo(tris));
            Assert.That(mesh.normals, Is.EqualTo(norms));
            Assert.That(mesh.uv, Is.EqualTo(uvs));
            Assert.That(mesh.bounds.size, Is.EqualTo(new Vector3(2f, 2f, 0f)));
        });

        var go = new GameObject("MeshHolder");
        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;
        Assert.That(mf.sharedMesh, Is.SameAs(mesh));
        Assert.That(mf.mesh, Is.SameAs(mesh));

        var mr = go.AddComponent<MeshRenderer>();
        var mpb = new MaterialPropertyBlock();
        var colorId = Shader.PropertyToID("_ShieldColor");
        var floatId = Shader.PropertyToID("_CrackIntensity");
        var vecId = Shader.PropertyToID("_HitPoint");
        mpb.SetColor(colorId, Color.cyan);
        mpb.SetFloat(floatId, 0.75f);
        mpb.SetVector(vecId, new Vector4(1f, 2f, 3f, 1f));
        mr.SetPropertyBlock(mpb);

        Assert.Multiple(() =>
        {
            Assert.That(mpb.GetColor(colorId), Is.EqualTo(Color.cyan));
            Assert.That(mpb.GetFloat(floatId), Is.EqualTo(0.75f).Within(1e-5f));
            Assert.That(mpb.GetVector(vecId), Is.EqualTo(new Vector4(1f, 2f, 3f, 1f)));
            Assert.That(_meshModule.GetAssignedPropertyBlock(mr), Is.SameAs(mpb));
        });

        mpb.Clear();
        Assert.That(mpb.GetColor(colorId), Is.EqualTo(Color.clear));
        Assert.That(mpb.GetFloat(floatId), Is.EqualTo(0f));
        Assert.That(mpb.GetVector(vecId), Is.EqualTo(Vector4.zero));

        mesh.Clear(false);
        mesh.RecalculateBounds();
        Assert.That(mesh.vertices, Is.Empty);
        Assert.That(mesh.triangles, Is.Empty);
        Assert.That(mesh.bounds.size, Is.EqualTo(Vector3.zero));
    }
}
