using System.Security.Claims;
using Bonsai.Areas.Front.Logic.Auth;
using Bonsai.Areas.Front.ViewModels.Auth;
using Bonsai.Code.Utils.Validation;
using Bonsai.Data.Models;
using Bonsai.Localization;
using Bonsai.Tests.Common;
using Microsoft.AspNetCore.Identity;

namespace Bonsai.Tests.Unit.Front;

/// <summary>
/// Registration and local login. The first registered user becomes an administrator, later ones need validation.
/// </summary>
public class AuthServiceTests
{
    [Fact]
    public async Task First_user_becomes_a_validated_admin_and_later_users_are_unvalidated()
    {
        await using var ts = await CreateServicesAsync();
        var auth = ts.Get<AuthService>();

        Assert.True(await auth.IsFirstUserAsync());

        var first = await auth.RegisterAsync(Register("first@test.local"), null);
        Assert.True(first.IsValidated);
        Assert.Equal(AuthType.Password, first.User.AuthType);
        Assert.False(await auth.IsFirstUserAsync());

        var second = await auth.RegisterAsync(Register("second@test.local"), null);
        Assert.False(second.IsValidated);

        var userMgr = ts.Get<UserManager<AppUser>>();
        Assert.Equal(["Admin"], await userMgr.GetRolesAsync(first.User));
        Assert.Equal(["Unvalidated"], await userMgr.GetRolesAsync(second.User));
        Assert.True(await userMgr.CheckPasswordAsync(second.User, "secret1"));

        Assert.Equal(first.User.Id, first.Principal.FindFirstValue(ClaimTypes.NameIdentifier));
    }

    [Fact]
    public async Task External_registration_stores_the_login_instead_of_a_password()
    {
        await using var ts = await CreateServicesAsync();
        var vm = Register("ext@test.local");
        vm.Password = vm.PasswordCopy = null;

        var result = await ts.Get<AuthService>().RegisterAsync(vm, new ExternalLoginData("Google", "google-key-1"));

        Assert.Equal(AuthType.ExternalProvider, result.User.AuthType);
        var userMgr = ts.Get<UserManager<AppUser>>();
        Assert.False(await userMgr.HasPasswordAsync(result.User));
        Assert.Equal(result.User.Id, (await userMgr.FindByLoginAsync("Google", "google-key-1"))?.Id);
    }

    [Fact]
    public async Task Registration_is_validated()
    {
        await using var ts = await CreateServicesAsync();
        var auth = ts.Get<AuthService>();
        await auth.RegisterAsync(Register("taken@test.local"), null);

        var vm = Register("taken@test.local");
        vm.Birthday = "someday";
        vm.Password = "123";
        vm.PasswordCopy = "456";

        var ex = await Assert.ThrowsAsync<ValidationException>(() => auth.RegisterAsync(vm, null));

        Assert.Contains(ex.Errors, x => x.Key == "Birthday" && x.Value == Texts.AuthService_Error_InvalidBirthday);
        Assert.Contains(ex.Errors, x => x.Key == "Email" && x.Value == Texts.AuthService_Error_EmailAlreadyExists);
        Assert.Contains(ex.Errors, x => x.Key == "Password" && x.Value == Texts.AuthService_Error_PasswordTooShort);
        Assert.Contains(ex.Errors, x => x.Key == "PasswordCopy" && x.Value == Texts.AuthService_Error_PasswordDoesNotMatch);
    }

    [Fact]
    public async Task Current_user_info()
    {
        await using var ts = await CreateServicesAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor, "ed@test.local");
        var user = await ts.CreateUserAsync(UserRole.User);
        var auth = ts.Get<AuthService>();

        var info = await auth.GetCurrentUserAsync(editor);
        Assert.Equal("Test Editor", info.Name);
        Assert.Equal("ed@test.local", info.Email);
        Assert.True(info.IsAdministrator);
        Assert.True(info.IsValidated);

        Assert.False((await auth.GetCurrentUserAsync(user)).IsAdministrator);
        Assert.Null(await auth.GetCurrentUserAsync(null));
        Assert.Null(await auth.GetCurrentUserAsync(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Fact]
    public async Task Local_login_checks_the_password()
    {
        await using var ts = await CreateServicesAsync();
        await ts.CreateUserAsync(UserRole.User, "login@test.local");
        var auth = ts.Get<AuthService>();

        Assert.Equal(LoginStatus.Succeeded, (await auth.LocalLoginAsync(new LocalLoginVM { Login = "LOGIN@test.local", Password = "123456" })).Status);
        Assert.Equal(LoginStatus.Failed, (await auth.LocalLoginAsync(new LocalLoginVM { Login = "login@test.local", Password = "wrong" })).Status);
        Assert.Equal(LoginStatus.Failed, (await auth.LocalLoginAsync(new LocalLoginVM { Login = "nobody@test.local", Password = "123456" })).Status);
    }

    [Fact]
    public void Registration_data_is_read_from_external_claims()
    {
        const string ns = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/";
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ns + "givenname", "Иван"),
            new Claim(ns + "surname", "Иванов"),
            new Claim(ns + "emailaddress", "ivan@test.local"),
            new Claim(ns + "dateofbirth", "1990-01-15")
        ]));

        var vm = new AuthService(null, null, null, null).GetRegistrationData(principal);

        Assert.Equal("Иван", vm.FirstName);
        Assert.Equal("Иванов", vm.LastName);
        Assert.Equal("ivan@test.local", vm.Email);
        Assert.Equal("1990.01.15", vm.Birthday);
    }


    private static Task<TestServices> CreateServicesAsync() => TestServices.CreateAsync(DbTemplate.Empty);
    private static RegisterUserVM Register(string email)
    {
        return new RegisterUserVM
        {
            Email = email,
            FirstName = "Ivan",
            LastName = "Ivanov",
            Birthday = "1990.01.01",
            Password = "secret1",
            PasswordCopy = "secret1"
        };
    }
}
