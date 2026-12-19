using System;
using System.IO;
using NUnit.Framework;
using ValheimVehicles.Injections;

namespace ValheimVehicles.Tests;

[TestFixture]
public class CustomTextureGroupTests
{
  [SetUp]
  public void SetUp()
  {
    CustomTextureGroup.ClearGroups();
  }

  [TearDown]
  public void TearDown()
  {
    CustomTextureGroup.ClearGroups();
  }

  [Test]
  public void GetOrCreate_CreatesAndReturnsSameInstance()
  {
    Assert.That(CustomTextureGroup.Get("Sails"), Is.Null);

    var created = CustomTextureGroup.GetOrCreate("Sails");
    var fetched = CustomTextureGroup.Get("Sails");
    var again = CustomTextureGroup.GetOrCreate("Sails");

    Assert.That(created, Is.Not.Null);
    Assert.That(fetched, Is.SameAs(created));
    Assert.That(again, Is.SameAs(created));
  }

  [Test]
  public void AddTexture_ByName_RegistersLookupHashAndIndexAndRejectsDuplicates()
  {
    var group = CustomTextureGroup.GetOrCreate("Patterns");
    var first = new CustomTexture();
    var second = new CustomTexture();
    var duplicate = new CustomTexture();

    Assert.That(group.AddTexture("checker", first), Is.True);
    Assert.That(group.AddTexture("stripe", second), Is.True);
    Assert.That(group.AddTexture("checker", duplicate), Is.False);

    Assert.That(group.Textures.Count, Is.EqualTo(2));
    Assert.That(first.Index, Is.EqualTo(0));
    Assert.That(second.Index, Is.EqualTo(1));
    Assert.That(group.GetTextureByName("checker"), Is.SameAs(first));
    Assert.That(group.GetTextureByName("missing"), Is.Null);
    Assert.That(group.GetTextureByHash(CustomTextureGroup.GetTextureHash("checker")), Is.SameAs(first));
    Assert.That(group.GetTextureByHash(CustomTextureGroup.GetTextureHash("missing")), Is.Null);
  }

  [Test]
  public void AddTexture_RejectsNullOrEmptyInputs()
  {
    var group = CustomTextureGroup.GetOrCreate("Logos");

    Assert.That(group.AddTexture("", new CustomTexture()), Is.False);
    Assert.That(group.AddTexture("   ", new CustomTexture()), Is.False);
    Assert.That(group.AddTexture("stag", (CustomTexture)null!), Is.False);
    Assert.That(group.AddTexture("stag", null, null), Is.False);
    Assert.That(group.AddTexture("", null, null), Is.False);

    group.AddTexture((CustomTexture)null!);
    group.AddTexture(new CustomTexture());

    Assert.That(group.Textures.Count, Is.EqualTo(0));
  }

  [TestCase("sail.png", true)]
  [TestCase("pirate_skull.JPG", true)]
  [TestCase("banner.jpeg", true)]
  [TestCase("sail_normal.png", false)]
  [TestCase("sail_NORMAL.jpg", false)]
  [TestCase("readme.txt", false)]
  [TestCase("", false)]
  [TestCase("   ", false)]
  public void IsSupportedTextureFile_FiltersExtensionsAndNormals(string file, bool expected)
  {
    Assert.That(CustomTextureGroup.IsSupportedTextureFile(file), Is.EqualTo(expected));
  }

  [Test]
  public void GetFilesFromDirectory_MissingOrEmptyPath_ReturnsEmpty()
  {
    Assert.That(CustomTextureGroup.GetFilesFromDirectory(""), Is.Empty);
    Assert.That(CustomTextureGroup.GetFilesFromDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))), Is.Empty);
  }

  [Test]
  public void GetFilesFromDirectory_ExistingDirectory_ReturnsFiles()
  {
    var tempDir = Path.Combine(Path.GetTempPath(), "vv_tex_test_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempDir);
    try
    {
      var filePath = Path.Combine(tempDir, "custom.png");
      File.WriteAllText(filePath, "stub");

      var files = CustomTextureGroup.GetFilesFromDirectory(tempDir);
      Assert.That(files, Has.Length.EqualTo(1));
      Assert.That(files[0], Is.EqualTo(filePath));
    }
    finally
    {
      Directory.Delete(tempDir, true);
    }
  }
}
