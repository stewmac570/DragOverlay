using StewMac.Theme;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CastleOverlayV2.Utils
{
    /// <summary>
    /// Channel to trace colour. The design system has six chart series colours, so the channels take
    /// them in channel list order and the six repeat (channel 7 is series 1 again). Each channel keeps
    /// one stable colour; the focused-channel model stops two neighbours with the same colour clashing.
    /// The colours come from the live theme, so they follow light and dark.
    /// </summary>
    public static class ChannelColorMap
    {
        private static readonly Dictionary<string, int> OrderIndex = ChannelText.Order
            .Select((name, index) => (name, index))
            .GroupBy(pair => pair.name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().index, StringComparer.OrdinalIgnoreCase);

        public static ScottPlot.Color GetColor(string channelName)
        {
            if (OrderIndex.TryGetValue(channelName, out int index))
                return StewMacChart.Series(index + 1);

            // A channel the list does not know yet still gets a series colour, never an exception.
            return StewMacChart.Series(Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(channelName ?? "")) % 6 + 1);
        }
    }
}
