using ZKey.Mozc;

namespace ZKey.Tests;

public class ProtoTest
{
    [Fact]
    public void AVarintIsWrittenAsProtobufWritesIt()
    {
        // The example of the protobuf encoding guide: field 1, value 150.
        var writer = new ProtoWriter();
        writer.WriteVarint(1, 150);

        writer.ToArray().ShouldBe([8, 150, 1]);
    }

    [Fact]
    public void AStringIsWrittenAsProtobufWritesIt()
    {
        var writer = new ProtoWriter();
        writer.WriteString(2, "testing");

        writer.ToArray().ShouldBe([18, 7, 116, 101, 115, 116, 105, 110, 103]);
    }

    [Fact]
    public void AMessageInsideAMessage()
    {
        // The guide's example again: field 3 holds a message whose field 1 is 150.
        var inner = new ProtoWriter();
        inner.WriteVarint(1, 150);
        var writer = new ProtoWriter();
        writer.WriteMessage(3, inner);

        writer.ToArray().ShouldBe([26, 3, 8, 150, 1]);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(1UL)]
    [InlineData(127UL)]
    [InlineData(128UL)]
    [InlineData(16383UL)]
    [InlineData(16384UL)]
    [InlineData(4294967295UL)]
    [InlineData(ulong.MaxValue)]
    public void AVarintComesBackAsItWas(ulong value)
    {
        var writer = new ProtoWriter();
        writer.WriteVarint(5, value);

        var reader = new ProtoReader(writer.WrittenSpan);
        reader.Next().ShouldBeTrue();
        reader.Field.ShouldBe(5);
        reader.WireType.ShouldBe(0);
        reader.ReadVarint().ShouldBe(value);
        reader.Next().ShouldBeFalse();
    }

    [Fact]
    public void FieldsComeBackInOrder()
    {
        var entry = new ProtoWriter();
        entry.WriteString(1, "きょう");
        entry.WriteString(2, "今日");
        entry.WriteVarint(5, 1);
        var writer = new ProtoWriter();
        writer.WriteVarint(1, 42);
        writer.WriteMessage(4, entry);
        writer.WriteString(3, "");

        var reader = new ProtoReader(writer.WrittenSpan);
        reader.Next().ShouldBeTrue();
        reader.Field.ShouldBe(1);
        reader.ReadVarint().ShouldBe(42UL);

        reader.Next().ShouldBeTrue();
        reader.Field.ShouldBe(4);
        var inner = new ProtoReader(reader.ReadBytes());
        inner.Next().ShouldBeTrue();
        inner.ReadString().ShouldBe("きょう");
        inner.Next().ShouldBeTrue();
        inner.ReadString().ShouldBe("今日");
        inner.Next().ShouldBeTrue();
        inner.Field.ShouldBe(5);
        inner.ReadVarint().ShouldBe(1UL);
        inner.Next().ShouldBeFalse();

        reader.Next().ShouldBeTrue();
        reader.Field.ShouldBe(3);
        reader.ReadString().ShouldBe("");
        reader.Next().ShouldBeFalse();
    }

    [Fact]
    public void AFieldOfAnyKindCanBeSkipped()
    {
        byte[] data =
        [
            8, 150, 1,                      // field 1, varint
            17, 1, 2, 3, 4, 5, 6, 7, 8,     // field 2, 64 bits
            26, 2, 104, 105,                // field 3, bytes
            37, 1, 2, 3, 4,                 // field 4, 32 bits
            43, 8, 1, 44,                   // field 5, a group holding field 1
            48, 7,                          // field 6, varint
        ];

        var reader = new ProtoReader(data);
        for (var field = 1; field <= 5; field++)
        {
            reader.Next().ShouldBeTrue();
            reader.Field.ShouldBe(field);
            reader.Skip();
        }
        reader.Next().ShouldBeTrue();
        reader.Field.ShouldBe(6);
        reader.ReadVarint().ShouldBe(7UL);
        reader.Next().ShouldBeFalse();
    }

    [Fact]
    public void AGroupIsReadUpToItsOwnEnd()
    {
        // Mozc's candidates are proto2 groups. Field 2 is a group that holds field 1, a
        // group of another field (3) and field 4; what follows it is field 7.
        byte[] data = [19, 8, 5, 27, 8, 6, 28, 32, 9, 20, 56, 1];

        var reader = new ProtoReader(data);
        reader.Next().ShouldBeTrue();
        reader.Field.ShouldBe(2);
        reader.WireType.ShouldBe(3);
        var group = new ProtoReader(reader.ReadGroup());

        group.Next().ShouldBeTrue();
        group.Field.ShouldBe(1);
        group.ReadVarint().ShouldBe(5UL);
        group.Next().ShouldBeTrue();
        group.Field.ShouldBe(3);
        group.Skip();
        group.Next().ShouldBeTrue();
        group.Field.ShouldBe(4);
        group.ReadVarint().ShouldBe(9UL);
        group.Next().ShouldBeFalse();

        reader.Next().ShouldBeTrue();
        reader.Field.ShouldBe(7);
        reader.ReadVarint().ShouldBe(1UL);
        reader.Next().ShouldBeFalse();
    }

    [Fact]
    public void AGroupWithoutItsEndIsRefused()
    {
        var thrown = false;
        try
        {
            var reader = new ProtoReader([19, 8, 5]);
            reader.Next();
            reader.ReadGroup();
        }
        catch (InvalidDataException)
        {
            thrown = true;
        }
        thrown.ShouldBeTrue();
    }

    [Fact]
    public void AWireTypeThatDoesNotExistIsRefused()
    {
        var thrown = false;
        try
        {
            // Field 1 with wire type 6.
            var reader = new ProtoReader([14, 0]);
            reader.Next();
            reader.Skip();
        }
        catch (InvalidDataException)
        {
            thrown = true;
        }
        thrown.ShouldBeTrue();
    }
}
