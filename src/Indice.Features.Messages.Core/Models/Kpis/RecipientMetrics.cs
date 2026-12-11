using System.ComponentModel;

namespace Indice.Features.Messages.Core.Models.Kpis;

/// <summary>Statistics about message recipients.</summary>
[Description("Statistics about message delivery.")]
public class RecipientMetrics
{
    /// <summary>Total number of campaigns that have used this sender.</summary>
    [Description("Total number of campaigns.")]
    public int TotalCampaigns { get; set; }
    /// <summary>Total number of internal send attempts and Inbox messages created.</summary>
    [Description("Total number of messages dispatched or created in Inbox.")]
    public int TotalMessages { get; set; }
    /// <summary>Total number of recipients targeted by the message.</summary>
    /// <remarks>The number of contacts the campaign was sent out to. 0 when it has not been sent to a distribution list (drafts, global campaigns, not yet dispatched).</remarks>
    [Description("Total number of recipients targeted by the message.")]
    public int Total { get; set; }
    /// <summary>Number of distinct recipients reached by an internal send or Inbox creation event.</summary>
    [Description("Number of distinct recipients reached by an internal send or Inbox creation event.")]
    public int Reached { get; set; }
    /// <summary>Number of distinct recipients who opened or clicked a message, or engaged with an Inbox message.</summary>
    [Description("Number of distinct recipients who opened or clicked a message, or engaged with an Inbox message.")]
    public int Engaged { get; set; }
    /// <summary>Number of distinct recipients who clicked a link in a message.</summary>
    [Description("Number of distinct recipients who clicked a link in a message.")]
    public int Acted { get; set; }
    /// <summary>Number of distinct messages delivered to the recipient.</summary>
    [Description("Number of distinct messages delivered to the recipient.")]
    public int Delivered { get; set; }
    /// <summary>Total number of click events (not distinct messages or contacts).</summary>
    [Description("Total number of click events.")]
    public int Clicks { get; set; }
    /// <summary>Reachability coverage: the percentage of targeted recipients reached.</summary>
    [Description("Reachability coverage: the percentage of targeted recipients reached.")]
    public double Coverage => Total == 0 ? 0 : (double)Reached / Total;

    /// <summary>Average recipients targeted per campaign.</summary>
    [Description("Average recipients targeted per campaign.")]
    public int AvgTotal => TotalCampaigns > 0 ? (int)Math.Round(Total / (double)TotalCampaigns) : 0;
    /// <summary>Average recipients reached per campaign.</summary>
    [Description("Average recipients reached per campaign.")]
    public int AvgReached => TotalCampaigns > 0 ? (int)Math.Round(Reached / (double)TotalCampaigns) : 0;
    /// <summary>Average recipients engaged per campaign.</summary>
    [Description("Average recipients engaged per campaign.")]
    public int AvgEngaged => TotalCampaigns > 0 ? (int)Math.Round(Engaged / (double)TotalCampaigns) : 0;
    /// <summary>Average messages delivered per campaign.</summary>
    [Description("Average messages delivered per campaign.")]
    public int AvgDelivered => TotalCampaigns > 0 ? (int)Math.Round(Delivered / (double)TotalCampaigns) : 0;
    /// <summary>Average recipients who acted per campaign.</summary>
    [Description("Average recipients who acted per campaign.")]
    public int AvgActed => TotalCampaigns > 0 ? (int)Math.Round(Acted / (double)TotalCampaigns) : 0;
}
