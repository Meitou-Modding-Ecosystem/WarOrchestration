namespace War.Orchestration.Tests;

/// <summary>
/// The tag a fielded platoon carries through saves. Catches ids with colons split wrongly, or a foreign tag read as ours.
/// </summary>
public sealed class FieldTagTests
{
    [Fact]
    public void A_tag_reads_back_as_written_and_other_text_is_not_a_tag()
    {
        var tag = new FieldTag("town:9-test-INGAME", "vanilla:1406-gamedata.base", [3, 17, 42]);

        var read = FieldTag.Read(tag.Write());

        Assert.Equal(tag.NodeId, read!.NodeId);
        Assert.Equal(tag.SquadType, read.SquadType);
        Assert.Equal(tag.People, read.People);
        Assert.Null(FieldTag.Read("bathhouse-customers"));
        Assert.Null(FieldTag.Read("a|b|x"));
        Assert.Null(FieldTag.Read("|b|1"));
        Assert.Null(FieldTag.Read(null));
    }
}
