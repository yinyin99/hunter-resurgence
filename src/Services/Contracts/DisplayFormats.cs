namespace Resurgence.Services;

/// <summary>The date and time formats a player can choose in Game settings and the account keeps (<see cref="IAccountService.SetDateFormatAsync"/>, <see cref="IAccountService.SetTimeFormatAsync"/>), as .NET patterns; the first of each is the default.
/// The server holds the same lists (<c>Store.DateFormats</c>, <c>Store.TimeFormats</c>) to check what it stores; a test keeps them equal.</summary>
public static class DisplayFormats
{
    /// <summary>Year-month-day, day/month/year, month/day/year.</summary>
    public static readonly string[] Dates = ["yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy"];

    /// <summary>24-hour 14:30, 12-hour 2:30 PM.</summary>
    public static readonly string[] Times = ["HH:mm", "h:mm tt"];
}
