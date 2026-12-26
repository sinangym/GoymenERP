using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>AG-049: the four buckets as the plan's acceptance example states them, and the edges proje kuralı ruled on.</summary>
public sealed class SalesQuantityBucketsTests
{
    private static SalesQuantityBucketsV1 Buckets(decimal committed, params SalesQuantityBucketLine[] lines) =>
        SalesQuantityBuckets.Of(committed, lines);

    private static SalesQuantityBucketLine L(decimal determined, decimal? shipped, decimal? open) => new(determined, shipped, open);

    [Fact]
    public void AG_049_a_100_t_bagalanti_with_20_t_bound_8_t_requested_and_5_t_shipped_is_80_12_3_5()
    {
        Assert.Equal(new SalesQuantityBucketsV1("80", "12", "3", "5", "0", "0", "5", "95"), Buckets(100m, L(20m, 5m, 3m)));
    }

    [Fact]
    public void AG_049_an_approved_increase_of_the_share_from_20_to_22_takes_only_2_t_of_the_undetermined()
    {
        Assert.Equal(new SalesQuantityBucketsV1("78", "14", "3", "5", "0", "0", "5", "95"), Buckets(100m, L(22m, 5m, 3m)));
    }

    [Fact]
    public void AG_049_a_shipment_without_a_request_is_shipped_and_the_request_stays_open_and_the_four_still_add_up()
    {
        // 8 t requested, 5 t shipped independently: the request is still open for 8, 7 t not requested; 80 + 7 + 8 + 5 = 100.
        Assert.Equal(new SalesQuantityBucketsV1("80", "7", "8", "5", "0", "0", "5", "95"), Buckets(100m, L(20m, 5m, 8m)));
    }

    [Fact]
    public void AG_049_a_line_shipped_beyond_its_share_never_turns_a_bucket_negative_and_shows_the_excess()
    {
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "0", "20", "3", "0", "23", "80"), Buckets(100m, L(20m, 23m, 0m)));
    }

    /// <summary>SAT-D561: only the part inside the share counts to the bağlantı; binding the rest later moves the share alone.</summary>
    [Fact]
    public void SAT_D561_25_shipped_on_a_share_of_20_counts_20_and_binding_the_5_later_leaves_75()
    {
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "0", "20", "5", "0", "25", "80"), Buckets(100m, L(20m, 25m, 0m)));
        Assert.Equal(new SalesQuantityBucketsV1("75", "0", "0", "25", "0", "0", "25", "75"), Buckets(100m, L(25m, 25m, 0m)));
        // The shipment cancelled: the physical quantity goes, the share stays; the share lowered: the share goes, the shipment stays.
        Assert.Equal(new SalesQuantityBucketsV1("75", "25", "0", "0", "0", "0", "0", "100"), Buckets(100m, L(25m, 0m, 0m)));
        Assert.Equal(new SalesQuantityBucketsV1("85", "0", "0", "15", "10", "0", "25", "85"), Buckets(100m, L(15m, 25m, 0m)));
        // One line's excess never fills another line's share.
        Assert.Equal(new SalesQuantityBucketsV1("60", "20", "0", "20", "5", "0", "25", "80"), Buckets(100m, L(20m, 25m, 0m), L(20m, 0m, 0m)));
    }

    /// <summary>SAT-D561 returns: 25 shipped and bound, 5 accepted back → still 75 left, 5 wait for a correction; released by a person → 80.</summary>
    [Fact]
    public void SAT_D561_a_return_never_moves_the_share_by_itself_and_names_what_waits_for_a_correction()
    {
        static SalesQuantityBucketLine R(decimal share, decimal shipped, decimal? returned) => new(share, shipped, 0m, returned);
        Assert.Equal(new SalesQuantityBucketsV1("75", "0", "0", "25", "0", "0", "25", "75", "5", "20", "5"), Buckets(100m, R(25m, 25m, 5m)));
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "0", "20", "5", "0", "25", "80", "5", "20", "0"), Buckets(100m, R(20m, 25m, 5m)));
        // A share not shipped yet is no correction, nor is a return the over-shipment already absorbs; the excess of one line never hides another's.
        Assert.Equal(new SalesQuantityBucketsV1("80", "15", "0", "5", "0", "0", "5", "95", "0", "5", "0"), Buckets(100m, R(20m, 5m, 0m)));
        Assert.Equal("3", Buckets(100m, R(10m, 20m, 5m), R(10m, 10m, 3m)).ShareCorrectionWaiting);
        // Unread returns leave their three figures unknown and the others as they are.
        Assert.Equal(new SalesQuantityBucketsV1("75", "0", "0", "25", "0", "0", "25", "75"), Buckets(100m, R(25m, 25m, null)));
    }

    [Fact]
    public void AG_049_a_request_beyond_the_share_with_nothing_shipped_is_never_called_over_shipped()
    {
        // inceleme: 25 requested, then the line bound with a share of 20, nothing shipped. 80 + 0 + 25 + 0 = 100 + 5.
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "25", "0", "0", "5", "0", "100"), Buckets(100m, L(20m, 0m, 25m)));
        // 23 shipped and 4 still requested on a share of 20: 3 really over-shipped, 4 requested beyond the share.
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "4", "20", "3", "4", "23", "80"), Buckets(100m, L(20m, 23m, 4m)));
        // 18 shipped and 5 requested: only 3 of the 5 are beyond the share, nothing is over-shipped.
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "5", "18", "0", "3", "18", "82"), Buckets(100m, L(20m, 18m, 5m)));
    }

    [Fact]
    public void AG_049_an_owner_that_did_not_answer_leaves_the_shipment_buckets_unknown_never_zero()
    {
        Assert.Equal(new SalesQuantityBucketsV1("80", null, null, null, null, null, null, null), Buckets(100m, L(20m, null, null)));
        Assert.Equal(new SalesQuantityBucketsV1("100", "0", "0", "0", "0", "0", "0", "100", "0", "0", "0"), Buckets(100m));
    }

    [Fact]
    public void AG_049_an_order_line_without_a_bagalanti_has_nothing_undetermined_and_a_withdrawn_request_is_not_open()
    {
        // The order line is its own determination: 20 ordered, 5 shipped, the 3 t request withdrawn → open 0, not requested 15.
        Assert.Equal(new SalesQuantityBucketsV1("0", "15", "0", "5", "0", "0", "5", "15"), Buckets(20m, L(20m, 5m, 0m)));
        Assert.Equal(new SalesQuantityBucketsV1("0", "12", "3", "5", "0", "0", "5", "15"), Buckets(20m, L(20m, 5m, 3m)));
    }
}
