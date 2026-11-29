namespace Bonsai.Tests.UI.Infrastructure;

/// <summary>
/// The account a browser context is logged in with.
/// </summary>
public enum Role
{
    /// <summary>Not logged in.</summary>
    Anonymous,

    /// <summary>The demo administrator (BonsaiAppFactory.AdminEmail).</summary>
    Admin,

    /// <summary>An editor account created by <see cref="UiAssemblyFixture"/>.</summary>
    Editor,

    /// <summary>A plain reader account created by <see cref="UiAssemblyFixture"/>.</summary>
    User
}
