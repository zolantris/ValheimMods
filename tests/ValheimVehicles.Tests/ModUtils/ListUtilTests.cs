using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Helpers;

namespace ValheimVehicles.Tests.ModUtils;

[TestFixture]
public class ListUtilTests
{
  private sealed class SampleItem
  {
    public string? Name { get; set; }
    public object? Tag { get; set; }
  }

  [Test]
  public void FastRemove_RemovesPresentItemBySwappingLast_AndIgnoresMissing()
  {
    var list = new List<string> { "a", "b", "c", "d" };
    list.FastRemove("b");
    Assert.That(list, Is.EqualTo(new[] { "a", "d", "c" }));

    list.FastRemove("missing");
    Assert.That(list, Is.EqualTo(new[] { "a", "d", "c" }));

    var single = new List<string> { "only" };
    single.FastRemove("only");
    Assert.That(single, Is.Empty);

    var empty = new List<string>();
    Assert.DoesNotThrow(() => empty.FastRemove("x"));
    Assert.That(empty, Is.Empty);
  }

  [Test]
  public void FastRemoveAt_SwapsLastAndDecrementsIndex_AndGuardsOutOfRange()
  {
    var list = new List<int> { 10, 20, 30, 40 };

    var neg = -1;
    list.FastRemoveAt(ref neg);
    Assert.Multiple(() =>
    {
      Assert.That(neg, Is.EqualTo(-1));
      Assert.That(list, Is.EqualTo(new[] { 10, 20, 30, 40 }));
    });

    var tooHigh = 4;
    list.FastRemoveAt(ref tooHigh);
    Assert.Multiple(() =>
    {
      Assert.That(tooHigh, Is.EqualTo(4));
      Assert.That(list, Is.EqualTo(new[] { 10, 20, 30, 40 }));
    });

    var idx = 1;
    list.FastRemoveAt(ref idx);
    Assert.Multiple(() =>
    {
      Assert.That(idx, Is.EqualTo(0));
      Assert.That(list, Is.EqualTo(new[] { 10, 40, 30 }));
    });

    var lastIdx = 2;
    list.FastRemoveAt(ref lastIdx);
    Assert.Multiple(() =>
    {
      Assert.That(lastIdx, Is.EqualTo(1));
      Assert.That(list, Is.EqualTo(new[] { 10, 40 }));
    });
  }

  [Test]
  public void FastRemoveByKey_RemovesItemsWithNullProperty_AndSkipsMissingProperty()
  {
    var list = new List<SampleItem>
    {
      new() { Name = "first", Tag = new object() },
      new() { Name = null, Tag = new object() },
      new() { Name = null, Tag = null },
      new() { Name = "last", Tag = new object() }
    };

    list.FastRemoveByKey("NonExistentProperty");
    Assert.That(list, Has.Count.EqualTo(4));

    list.FastRemoveByKey(nameof(SampleItem.Name));
    Assert.That(list, Has.Count.EqualTo(2));
    Assert.Multiple(() =>
    {
      Assert.That(list[0].Name, Is.EqualTo("first"));
      Assert.That(list[1].Name, Is.EqualTo("last"));
    });

    var empty = new List<SampleItem>();
    Assert.DoesNotThrow(() => empty.FastRemoveByKey(nameof(SampleItem.Name)));
  }

  [TestCase(false)]
  [TestCase(true)]
  public void HasNonNullProperty_HandlesValidNullAndMissingKeys(bool hasDebug)
  {
    var item = new SampleItem { Name = "alpha", Tag = null };

    Assert.Multiple(() =>
    {
      Assert.That(ListUtil.HasNonNullProperty(item, nameof(SampleItem.Name), hasDebug), Is.True);
      Assert.That(ListUtil.HasNonNullProperty(item, nameof(SampleItem.Tag), hasDebug), Is.False);
      Assert.That(ListUtil.HasNonNullProperty(item, "DoesNotExist", hasDebug), Is.False);
    });
  }

  [Test]
  public void TryGetValidElement_HandlesBoundsNullAndPropertyValidation()
  {
    var valid = new SampleItem { Name = "ok", Tag = 1 };
    var missingTag = new SampleItem { Name = "partial", Tag = null };
    var list = new List<SampleItem?> { null, missingTag, valid };

    // Out of range
    var neg = -1;
    Assert.Multiple(() =>
    {
      Assert.That(list.TryGetValidElement(ref neg, out var negResult), Is.False);
      Assert.That(negResult, Is.Null);
    });

    var over = list.Count;
    Assert.Multiple(() =>
    {
      Assert.That(list.TryGetValidElement(ref over, out var overResult), Is.False);
      Assert.That(overResult, Is.Null);
    });

    // Null element at index 0 is removed via FastRemoveAt (valid swaps into index 0, index becomes -1).
    var idx = 0;
    Assert.Multiple(() =>
    {
      Assert.That(list.TryGetValidElement(ref idx, out var nullResult, hasDebug: true), Is.False);
      Assert.That(nullResult, Is.Null);
      Assert.That(idx, Is.EqualTo(-1));
      Assert.That(list, Has.Count.EqualTo(2));
      Assert.That(list[0], Is.SameAs(valid));
    });

    // Empty propertyKeys behaves like null propertyKeys (returns true).
    idx = 0;
    Assert.Multiple(() =>
    {
      Assert.That(list.TryGetValidElement(ref idx, new List<string>(), out var emptyKeysResult), Is.True);
      Assert.That(emptyKeysResult, Is.SameAs(valid));
    });

    // Matching propertyKeys succeeds.
    var requiredKeys = new List<string> { nameof(SampleItem.Name), nameof(SampleItem.Tag) };
    idx = 0;
    Assert.Multiple(() =>
    {
      Assert.That(list.TryGetValidElement(ref idx, requiredKeys, out var validResult), Is.True);
      Assert.That(validResult, Is.SameAs(valid));
    });

    // Element failing property check is removed via FastRemoveAt.
    idx = 1;
    Assert.Multiple(() =>
    {
      Assert.That(list.TryGetValidElement(ref idx, requiredKeys, out var invalidResult, hasDebug: true), Is.False);
      Assert.That(invalidResult, Is.Null);
      Assert.That(idx, Is.EqualTo(0));
      Assert.That(list, Has.Count.EqualTo(1));
      Assert.That(list[0], Is.SameAs(valid));
    });
  }
}
