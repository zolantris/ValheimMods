using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BepInEx.Logging;
using NUnit.Framework;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class ClassValidatorTests
{
  private List<(LogLevel Level, string Data)> _fallback = null!;

  private class ValidSample
  {
    public static string StaticRequired = "ok";
    public string InstanceRequired = "ok";
    [SkipValidation] public string? SkippedInstance = null;
    [SkipValidation] public static string? SkippedStatic = null;
    public string? AutoProp { get; set; } // compiler-generated backing field is skipped
  }

  private class InvalidSample
  {
    public static string? NullStatic = null;
    public string? NullInstance = null;
    public string? SkippedByRegex = null;
    public static string? StaticSkippedByRegex = null;
  }

  [SetUp]
  public void SetUp()
  {
    LoggerProvider.ResetForTesting();
    _fallback = new List<(LogLevel, string)>();
    LoggerProvider.FallbackLogSink = (lvl, msg) => _fallback.Add((lvl, msg));
  }

  [TearDown]
  public void TearDown()
  {
    LoggerProvider.ResetForTesting();
  }

  [Test]
  public void ValidateRequiredNonNullFields_ReturnsTrue_WhenAllRequiredFieldsPopulated()
  {
    var sample = new ValidSample();

    Assert.That(ClassValidator.ValidateRequiredNonNullFields(typeof(ValidSample), sample), Is.True);
    Assert.That(ClassValidator.ValidateRequiredNonNullFields<ValidSample>(sample), Is.True);
    Assert.That(ClassValidator.ValidateRequiredNonNullFields(sample, skipStatic: false), Is.True);
    Assert.That(_fallback, Is.Empty);
  }

  [Test]
  public void ValidateRequiredNonNullFields_DetectsNullStaticAndInstanceFields_AndLogsWhenEnabled()
  {
    var sample = new InvalidSample();

    Assert.That(ClassValidator.ValidateRequiredNonNullFields(typeof(InvalidSample), sample, canLog: true), Is.False);
    Assert.That(_fallback, Is.Not.Empty);

    _fallback.Clear();
    Assert.That(ClassValidator.ValidateRequiredNonNullFields(sample, skipStatic: false, canLog: false), Is.False);
    Assert.That(_fallback, Is.Empty);

    // Instance-only check with skipStatic: true
    Assert.That(ClassValidator.ValidateRequiredNonNullFields(sample, skipStatic: true, canLog: false), Is.False);
  }

  [Test]
  public void ValidateRequiredNonNullFields_RespectsSkipRegex_And_ThrowsOnNullInstanceOverload()
  {
    var sample = new InvalidSample { NullInstance = "set" };
    var skipAll = new Regex("^(NullStatic|SkippedByRegex|StaticSkippedByRegex)$");

    Assert.That(ClassValidator.ValidateRequiredNonNullFields(typeof(InvalidSample), sample, skipRegex: skipAll), Is.True);
    Assert.Throws<ArgumentNullException>(() => ClassValidator.ValidateRequiredNonNullFields((object)null!));
  }
}
