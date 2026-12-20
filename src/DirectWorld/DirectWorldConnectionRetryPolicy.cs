using System;
using System.Collections.Generic;

namespace DirectWorld;

/// <summary>
/// Tracks automatic client join retry attempts with an escalating backoff schedule
/// (default: 5s, 10s, 15s, 30s, 60s, 120s) before bailing out.
/// </summary>
public sealed class DirectWorldConnectionRetryPolicy
{
  public static readonly float[] DefaultBackoffSeconds =
  {
    5f,
    10f,
    15f,
    30f,
    60f,
    120f
  };

  private readonly float[] _backoffSeconds;

  public DirectWorldConnectionRetryPolicy(float[]? backoffSeconds = null)
  {
    var source = backoffSeconds ?? DefaultBackoffSeconds;
    _backoffSeconds = new float[source.Length];
    for (var i = 0; i < source.Length; i++)
    {
      var value = source[i];
      if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
      {
        throw new ArgumentOutOfRangeException(
          nameof(backoffSeconds),
          $"Backoff delay at index {i} must be a finite non-negative number.");
      }

      _backoffSeconds[i] = value;
    }
  }

  public IReadOnlyList<float> BackoffSeconds => _backoffSeconds;

  /// <summary>
  /// Total connection attempts consumed so far (1 = initial immediate attempt,
  /// 2..N+1 = backoff retries).
  /// </summary>
  public int AttemptCount { get; private set; }

  /// <summary>
  /// Maximum number of attempts (1 initial immediate attempt + all backoff retries).
  /// </summary>
  public int MaxAttempts => _backoffSeconds.Length + 1;

  public bool IsExhausted => AttemptCount >= MaxAttempts;

  /// <summary>
  /// Consumes the next connection attempt and outputs the wait duration in seconds.
  /// The first attempt has a 0s delay; subsequent attempts follow the backoff schedule.
  /// Returns false once all attempts are exhausted.
  /// </summary>
  public bool TryConsumeNextDelay(out float delaySeconds)
  {
    if (AttemptCount == 0)
    {
      AttemptCount = 1;
      delaySeconds = 0f;
      return true;
    }

    var retryIndex = AttemptCount - 1;
    if (retryIndex >= _backoffSeconds.Length)
    {
      delaySeconds = 0f;
      return false;
    }

    delaySeconds = _backoffSeconds[retryIndex];
    AttemptCount += 1;
    return true;
  }

  public void Reset()
  {
    AttemptCount = 0;
  }
}
