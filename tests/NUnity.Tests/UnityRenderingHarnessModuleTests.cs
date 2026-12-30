using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace NUnity.Tests;

[TestFixture]
[NonParallelizable]
public class UnityRenderingHarnessModuleTests
{
    private UnityTestHarness _unity = null!;
    private UnityRenderingHarnessModule _rendering = null!;

    [SetUp]
    public void SetUp()
    {
        _rendering = new UnityRenderingHarnessModule();
        _unity = new UnityTestHarness().UseModule(_rendering);
    }

    [TearDown]
    public void TearDown()
    {
        _unity.Dispose();
    }

    [Test]
    public void ShaderAndMaterial_RoundTripPropertiesAndClone()
    {
        Assert.That(Shader.Find(""), Is.Null);
        var shader = Shader.Find("Sprites/Default");
        Assert.That(shader, Is.Not.Null);
        Assert.That(Shader.Find("Sprites/Default"), Is.SameAs(shader));

        var colorId = Shader.PropertyToID("_TintColor");
        var floatId = Shader.PropertyToID("_Alpha");
        var intId = Shader.PropertyToID("_Mode");

        var mat = new Material(shader)
        {
            color = new Color(0.2f, 0.4f, 0.6f, 0.8f),
            renderQueue = 3000
        };
        mat.SetColor(colorId, Color.red);
        mat.SetFloat(floatId, 0.5f);
        mat.SetInt(intId, 2);

        Assert.That(mat.shader, Is.SameAs(shader));
        Assert.That(mat.color, Is.EqualTo(new Color(0.2f, 0.4f, 0.6f, 0.8f)));
        Assert.That(mat.renderQueue, Is.EqualTo(3000));
        Assert.That(mat.GetColor(colorId), Is.EqualTo(Color.red));
        Assert.That(mat.GetFloat(floatId), Is.EqualTo(0.5f).Within(1e-5f));
        Assert.That(mat.HasProperty(colorId), Is.True);
        Assert.That(mat.HasProperty(floatId), Is.True);
        Assert.That(mat.HasProperty(intId), Is.True);
        Assert.That(mat.HasProperty(99999), Is.False);

        var clone = new Material(mat);
        Assert.That(clone.shader, Is.SameAs(shader));
        Assert.That(clone.renderQueue, Is.EqualTo(3000));
        Assert.That(clone.GetColor(colorId), Is.EqualTo(Color.red));
        Assert.That(clone.GetFloat(floatId), Is.EqualTo(0.5f).Within(1e-5f));
    }

    [Test]
    public void LineRenderer_TracksPositionsWidthsColorsAndFlags()
    {
        var go = new GameObject("line");
        var lr = go.AddComponent<LineRenderer>();

        var mat = new Material(Shader.Find("Sprites/Default"));
        lr.material = mat;
        lr.enabled = false;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.useWorldSpace = true;
        lr.loop = true;
        lr.textureMode = LineTextureMode.Tile;
        lr.positionCount = 2;
        lr.SetPosition(0, new Vector3(1f, 2f, 3f));
        lr.SetPosition(1, new Vector3(4f, 5f, 6f));
        lr.startWidth = 0.1f;
        lr.endWidth = 0.2f;
        lr.widthMultiplier = 1.5f;
        lr.startColor = Color.green;
        lr.endColor = Color.blue;

        Assert.That(lr.material, Is.SameAs(mat));
        Assert.That(lr.sharedMaterial, Is.SameAs(mat));
        Assert.That(lr.enabled, Is.False);
        Assert.That(lr.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
        Assert.That(lr.receiveShadows, Is.False);
        Assert.That(lr.useWorldSpace, Is.True);
        Assert.That(lr.loop, Is.True);
        Assert.That(lr.textureMode, Is.EqualTo(LineTextureMode.Tile));
        Assert.That(lr.positionCount, Is.EqualTo(2));
        Assert.That(lr.GetPosition(0), Is.EqualTo(new Vector3(1f, 2f, 3f)));
        Assert.That(lr.GetPosition(1), Is.EqualTo(new Vector3(4f, 5f, 6f)));
        Assert.That(lr.startWidth, Is.EqualTo(0.1f).Within(1e-5f));
        Assert.That(lr.endWidth, Is.EqualTo(0.2f).Within(1e-5f));
        Assert.That(lr.widthMultiplier, Is.EqualTo(1.5f).Within(1e-5f));
        Assert.That(lr.startColor, Is.EqualTo(Color.green));
        Assert.That(lr.endColor, Is.EqualTo(Color.blue));

        lr.positionCount = 1;
        Assert.That(lr.positionCount, Is.EqualTo(1));
        Assert.That(lr.GetPosition(5), Is.EqualTo(Vector3.zero));
        Assert.That(lr.GetPosition(-1), Is.EqualTo(Vector3.zero));

        lr.positionCount = 3;
        lr.SetPositions(new[] { new Vector3(7f, 8f, 9f), new Vector3(10f, 11f, 12f), new Vector3(13f, 14f, 15f) });
        Assert.That(lr.positionCount, Is.EqualTo(3));
        Assert.That(lr.GetPosition(2), Is.EqualTo(new Vector3(13f, 14f, 15f)));

        lr.positionCount = 2;
        lr.SetPositions(new[] { Vector3.right, Vector3.up, Vector3.forward, Vector3.one });
        Assert.That(lr.positionCount, Is.EqualTo(2));
        Assert.That(lr.GetPosition(0), Is.EqualTo(Vector3.right));
        Assert.That(lr.GetPosition(1), Is.EqualTo(Vector3.up));

        lr.sortingOrder = 12;
        Assert.That(lr.sortingOrder, Is.EqualTo(12));
        Assert.That(lr.bounds, Is.EqualTo(new Bounds(Vector3.zero, Vector3.one)));

        var altShader = Shader.Find("Unlit/Color");
        mat.shader = altShader;
        Assert.That(mat.shader, Is.SameAs(altShader));
    }

    [Test]
    public void LayerMask_UsesDefaultAndCustomMappings()
    {
        Assert.That(LayerMask.NameToLayer("piece"), Is.EqualTo(10));
        Assert.That(LayerMask.NameToLayer("unknown_layer"), Is.EqualTo(-1));

        _rendering.SetLayerMapping("custom_layer", 22);
        Assert.That(LayerMask.NameToLayer("custom_layer"), Is.EqualTo(22));
    }
}
