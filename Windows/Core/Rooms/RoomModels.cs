using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudyMeter;

public sealed class RoomException(string code) : Exception(code switch
{
    "code" => "만료되었거나 사용할 수 없는 코드예요. 멤버에게 새 코드를 요청해 주세요.",
    "rate" => "코드를 여러 번 틀렸어요. 10분 뒤에 다시 시도해 주세요.",
    "name" => "닉네임은 1~20자로 입력해 주세요.",
    "roomName" => "방 이름은 1~24자로 입력해 주세요.",
    "room" => "참여 중인 방을 찾지 못했어요.",
    "member" => "이미 참여 중인 방이에요.",
    "owner" => "방장은 방을 나갈 수 없어요.",
    "full" => "정원이 가득 찬 방이에요.",
    "denied" => "이 작업을 할 수 있는 권한이 없어요.",
    "disabled" => "스터디방 연결을 다시 확인하고 있어요.",
    "config" => "스터디방 연결 설정을 확인해 주세요.",
    "storage" => "이 PC의 스터디방 연결 정보를 읽거나 저장할 수 없어요.",
    "auth" => "이 PC의 스터디방 연결을 인증할 수 없어요.",
    "limited" => "요청이 많아요. 잠시 후 다시 시도해 주세요.",
    "invalid" => "입력한 내용과 PC의 날짜, 시간을 확인해 주세요.",
    _ => "스터디방에 연결할 수 없어요. 인터넷 연결을 확인해 주세요."
})
{
    public string Code { get; } = code;
}

public sealed record StudyRoom(string Id, string Name, string Owner, IReadOnlyList<string> Ids,
    bool AllowInvites, string? Code = null, DateTimeOffset? ExpiresAt = null);

public sealed record RoomPreview(string Id, string Name, string OwnerName, int Count);

public sealed record RoomRank(RoomPeer Person, int? Minutes, int? Rank, bool IsMe);

public sealed record RoomState(string Name, string Me, IReadOnlyList<StudyRoom> Rooms,
    IReadOnlyList<RoomPeer> Members, string? Error = null)
{
    public static readonly RoomState Empty = new("", "", [], []);
    public int Count => Members.Count(p => p.Studying);

    // Called on the UI thread after a queued transition. A member can leave
    // or stop studying before the tray has a chance to request a banner.
    public bool CanNotify(string id, bool enabled, bool studying, DateTimeOffset? lastSent, DateTimeOffset now)
        => enabled && !studying && id != Me &&
           (lastSent == null || now - lastSent.Value >= TimeSpan.FromHours(1)) &&
           Members.Any(p => p.Id == id && p.Studying);

    public IReadOnlyList<RoomPeer> InRoom(string? roomId)
    {
        if (roomId == null) return Members;
        var room = Rooms.FirstOrDefault(r => r.Id == roomId);
        return room == null ? [] : Members.Where(p => room.Ids.Contains(p.Id)).ToArray();
    }

    public IReadOnlyList<RoomRank> Ranks(string? roomId, bool weekly, int myMinutes,
        int? myWeekMinutes, long? myTierUnits, bool studying, int? myRunMinutes)
    {
        var peers = InRoom(roomId);
        if (peers.Count == 0) return [];
        var me = new RoomPeer(Me, Name, myMinutes, myWeekMinutes, myTierUnits,
            studying ? "study" : "rest", studying ? myRunMinutes : null, null);
        var rows = peers.Append(me)
            .Select(p => new RoomRank(p, p.State == "private" ? null :
                weekly ? p.WeekMinutes : p.Minutes, null, p.Id == Me))
            .OrderByDescending(r => r.Minutes)
            .ThenBy(r => r.Person.Name, StringComparer.Create(CultureInfo.GetCultureInfo("ko-KR"), true))
            .ThenByDescending(r => r.IsMe)
            .ThenBy(r => r.Person.Id, StringComparer.Ordinal).ToArray();
        for (var i = 0; i < rows.Length && rows[i].Minutes.HasValue; i++)
        {
            var rank = i > 0 && rows[i].Minutes == rows[i - 1].Minutes ? rows[i - 1].Rank : i + 1;
            rows[i] = rows[i] with { Rank = rank };
        }
        return rows;
    }
}

public sealed record RoomPeer(string Id, string Name, int? Minutes, int? WeekMinutes, long? TierUnits,
    string State, int? RunMinutes, DateTimeOffset? UpdatedAt, bool Sparse = false)
{
    public bool Studying => State == "study";
    public string StatusText => State switch
    {
        "rest" => "쉬는 중",
        "offline" => "오프라인",
        "study" when RunMinutes is int m && m > 0 => m < 60 ? $"{m}분째 공부 중" :
            m % 60 == 0 ? $"{m / 60}시간째 공부 중" : $"{m / 60}시간 {m % 60}분째 공부 중",
        "study" => "공부 중",
        _ => "비공개"
    };

    // Always project a confirmed server checkpoint, never the previous interpolated row.
    internal RoomPeer Visible(DateTimeOffset now)
    {
        if (UpdatedAt is not { } seen || State is not ("study" or "rest" or "offline"))
            return new RoomPeer(Id, Name, null, null, null, "private", null, null);

        var age = (now - seen).TotalSeconds;
        var day = RoomProtocol.Day(now);
        var sent = RoomProtocol.Day(seen);
        var state = day != sent || age >= (Sparse ? 360 : 180) ? "offline" : State;
        int? today = Minutes is >= 0 and <= 1440 ? Minutes : null;
        int? week = WeekMinutes <= 10080 && WeekMinutes >= today ? WeekMinutes : null;
        if (day != sent)
        {
            today = 0;
            var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
            if (sent < monday || sent >= monday.AddDays(7)) week = null;
        }
        int? run = state == "study" && RunMinutes > 0 && RunMinutes <= today ? RunMinutes : null;
        if (Sparse && state == "study" && age >= 60 && today is >= 0 and < 1440)
        {
            var advance = Math.Min(Math.Min(5, (int)(age / 60)),
                Math.Min(1440 - today.Value, 10080 - (week ?? 0)));
            today += advance;
            week += advance;
            if (advance > 0 && (run.HasValue || RunMinutes is null or 0)) run = (run ?? 0) + advance;
        }
        return this with { State = state, Minutes = today, WeekMinutes = week, RunMinutes = run,
            TierUnits = RoomProtocol.Tier(TierUnits) };
    }

    internal bool StartedAfter(RoomPeer old, DateTimeOffset now)
    {
        if (Id != old.Id || !Studying || UpdatedAt is not { } seen ||
            (now - seen).TotalSeconds is < -15 or > 60 || RoomProtocol.Day(seen) != RoomProtocol.Day(now)
            || seen <= old.UpdatedAt) return false;
        return old.State switch
        {
            "rest" => RunMinutes == null || (now - old.UpdatedAt)?.TotalSeconds < 180,
            "offline" => RunMinutes == null,
            _ => false
        };
    }
}

internal sealed record RoomShare(string Day, int Minutes, int? WeekMinutes, long? TierUnits,
    bool Studying, int? RunMinutes)
{
    internal Dictionary<string, string> Fields()
    {
        var fields = new Dictionary<string, string>
        {
            ["day"] = Day, ["minutes"] = Minutes.ToString(CultureInfo.InvariantCulture),
            ["studying"] = Studying ? "true" : "false", ["sync"] = "2"
        };
        if (WeekMinutes >= Minutes && WeekMinutes <= 10080)
            fields["weekMinutes"] = WeekMinutes.Value.ToString(CultureInfo.InvariantCulture);
        if (RoomProtocol.Tier(TierUnits) is { } tier)
            fields["tierUnits"] = tier.ToString(CultureInfo.InvariantCulture);
        if (Studying && RunMinutes > 0 && RunMinutes <= Minutes)
            fields["runMinutes"] = RunMinutes.Value.ToString(CultureInfo.InvariantCulture);
        return fields;
    }

    internal bool Due(RoomShare? previous, double seconds, bool legacy)
    {
        if (previous == null || Day != previous.Day || Studying != previous.Studying) return true;
        if (!Studying) return this != previous;
        return Minutes < previous.Minutes || seconds < 0 || seconds >= (legacy ? 120 : 300);
    }
}

internal static class RoomProtocol
{
    // The shared RPC partitions study days at 05:00 KST, also on Western Windows installations.
    internal static DateOnly Day(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime.AddHours(4));
    internal static string DayKey(DateTimeOffset now) => Day(now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    internal static long? Tier(long? units) => units is >= 0 and <= 3_600_000_000_000 ? units / 360000 * 360000 : null;

    public static string Code(string value)
    {
        var code = string.Concat(value.Where(c => c != '-' && !char.IsWhiteSpace(c))).ToUpperInvariant();
        if (code.Length != 8 || !code.All(char.IsAsciiHexDigit)) throw new RoomException("code");
        return code;
    }

    public static string Name(string value, bool room = false)
    {
        value = value.Trim();
        if (value.Length == 0 || value.EnumerateRunes().Count() > (room ? 24 : 20) || value.Any(char.IsControl))
            throw new RoomException(room ? "roomName" : "name");
        return value;
    }

    // PostgreSQL extract(epoch) includes fractional seconds.
    private sealed class Epoch : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            DateTimeOffset.UnixEpoch.AddTicks((long)(reader.GetDecimal() * TimeSpan.TicksPerSecond));

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
            writer.WriteNumberValue((value - DateTimeOffset.UnixEpoch).Ticks / (decimal)TimeSpan.TicksPerSecond);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new Epoch() } };

    internal static T Read<T>(JsonElement data) where T : class
    {
        try { return data.Deserialize<T>(Json) ?? throw new RoomException("network"); }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or ArgumentException or OverflowException)
        { throw new RoomException("network"); }
    }
}
