//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionEngine.MathLib;

namespace DivisionCompute.Tests;

internal static class Check
{
    public static void True(bool condition, string? message = null)
    {
        if (!condition)
            throw new Exception(message ?? "Expected condition to be true.");
    }

    public static void False(bool condition, string? message = null)
        => True(!condition, message ?? "Expected condition to be false.");

    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{message ?? "Values differ"}: expected {expected}, actual {actual}.");
    }

    public static void Contains(string text, string expected)
    {
        if (!text.Contains(expected, StringComparison.Ordinal))
            throw new Exception($"Expected text to contain '{expected}'.");
    }

    public static void DoesNotContain(string text, string unexpected)
    {
        if (text.Contains(unexpected, StringComparison.Ordinal))
            throw new Exception($"Expected text not to contain '{unexpected}'.");
    }

    public static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        T[] expectedArray = expected.ToArray();
        T[] actualArray = actual.ToArray();
        if (expectedArray.Length != actualArray.Length)
            throw new Exception($"Sequence lengths differ: expected {expectedArray.Length}, actual {actualArray.Length}.");

        for (int i = 0; i < expectedArray.Length; i++)
        {
            if (!EqualityComparer<T>.Default.Equals(expectedArray[i], actualArray[i]))
                throw new Exception($"Sequence differs at index {i}: expected {expectedArray[i]}, actual {actualArray[i]}.");
        }
    }

    public static void Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new Exception($"Expected {typeof(TException).Name}, but got {ex.GetType().Name}: {ex.Message}");
        }

        throw new Exception($"Expected {typeof(TException).Name}, but no exception was thrown.");
    }

    public static void NearlyEqual(float expected, float actual, float tolerance = 1e-5f)
    {
        if (float.IsNaN(actual) || MathF.Abs(expected - actual) > tolerance)
            throw new Exception($"Expected {expected} ± {tolerance}, actual {actual}.");
    }

    public static void NearlyEqual(uint expected, uint actual)
        => Equal(expected, actual);

    public static void VectorEqual(float4 expected, float4 actual, float tolerance = 1e-5f)
    {
        NearlyEqual(expected.x, actual.x, tolerance);
        NearlyEqual(expected.y, actual.y, tolerance);
        NearlyEqual(expected.z, actual.z, tolerance);
        NearlyEqual(expected.w, actual.w, tolerance);
    }
}
