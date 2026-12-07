using Microsoft.Graph.Models.ODataErrors;

namespace AfterHoursDecline;

public static class ErrorText
{
    public static string Describe(Exception ex) => ex switch
    {
        DeclineConfigurationException or InvalidDataException => ex.Message,
        ODataError graph => string.IsNullOrWhiteSpace(graph.Error?.Code)
            ? $"{nameof(ODataError)} {graph.ResponseStatusCode}"
            : $"{nameof(ODataError)} {graph.ResponseStatusCode} {graph.Error.Code}",
        _ => ex.GetType().Name
    };
}
