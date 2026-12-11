using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DiffusionNexus.Studio.Data.Store;

/// <summary>
/// Stores a <see cref="DateTimeOffset"/> as its UTC ticks, so SQLite compares and sorts dates as instants.
/// Only the instant is kept: a value reads back at offset zero.
/// </summary>
/// <remarks>
/// EF's <see cref="DateTimeOffsetToBinaryConverter"/> is not used: it packs the local clock ticks with the
/// offset, so 01:00 at +02:00 sorts after midnight UTC although it is an hour earlier, and it drops precision
/// below 0.1 ms. The old app's rows carry mixed offsets, so that would misorder them.
/// </remarks>
internal sealed class UtcTicksConverter() : ValueConverter<DateTimeOffset, long>(
    v => v.UtcTicks,
    ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
