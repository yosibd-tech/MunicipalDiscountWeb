namespace MunicipalDiscountWeb.Models;

/// <summary>A client read from tbClients, for a year present in tbYearlyDiscounts.</summary>
public class ClientInfo
{
    public string ClientNumber { get; set; } = "";
    public string ClientName   { get; set; } = "";
    public string WifeNumber   { get; set; } = "";
}
