// Copyright © Erickson Lopez. MIT License.
using System.Diagnostics;

namespace EricksonLopez.Pagination.Internal;

/// <summary>
/// Provides an ActivitySource for OpenTelemetry tracing.
/// </summary>
internal static class PaginationActivity
{
    /// <summary>
    /// Specifies the ActivitySource for emitting traces.
    /// </summary>
    public static readonly ActivitySource Source = new("EricksonLopez.Pagination");
}
