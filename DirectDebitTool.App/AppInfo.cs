namespace DirectDebitTool.App;

/// <summary>Product name, credits, licence, update source and disclaimer text shown in the app.</summary>
internal static class AppInfo
{
    public const string Name = "Xero Direct Debit ABA Tool";
    public const string Tagline = "Direct debit (ABA) files from your Xero invoices";
    public const string Author = "Jake Gardner";
    public const string Publisher = "Baseline Partners";
    /// <summary>Credit line — shown only in About & help.</summary>
    public const string Credit = "Made by " + Author + " of " + Publisher;
    public const string Website = "https://baselinepartners.com.au/";
    public const string Licence = "MIT Licence";

    /// <summary>GitHub repository ("owner/name") whose releases the app checks for new versions.</summary>
    public const string GitHubRepo = "heresjaken-new/xero-direct-debit-aba-tool";

    /// <summary>Bump when the disclaimer changes materially, so users see and accept it again.</summary>
    public const int DisclaimerVersion = 1;

    public static Version CurrentVersion => Core.UpdateChecker.ParseVersion(Application.ProductVersion) ?? new Version(0, 0, 0);
    public static string Version => CurrentVersion.ToString(3);

    /// <summary>Disclaimer for the first-run screen (no names).</summary>
    public static string Disclaimer => DisclaimerText(Name + " is free, open-source software released under the " + Licence + ".", "its author and publisher");

    /// <summary>Disclaimer for About & help, naming who made it.</summary>
    public static string DisclaimerWithCredit => DisclaimerText(
        Name + " was made by " + Author + " of " + Publisher + " and is released free for anyone to use, under the " + Licence + ".",
        Author + " and " + Publisher);

    private static string DisclaimerText(string intro, string who) =>
        intro + " You're free to download, use, copy and change it to suit your needs.\r\n\r\n"
        + "USE AT YOUR OWN RISK. The software is provided \"as is\", without warranty of any kind. To the extent permitted by law, "
        + who + " take no responsibility for your data, the security of this product, or any loss or "
        + "damage arising from its use, including incorrect, duplicated, missed or failed debits.\r\n\r\n"
        + "You are responsible for checking every file before you submit it to your bank, for keeping your clients' bank details "
        + "and Direct Debit Requests secure, and for meeting your bank's direct entry terms and BECS obligations.\r\n\r\n"
        + "This tool is not affiliated with or endorsed by Xero Limited or any bank.";
}
