using System.Security.Claims;
using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.ViewModels.Users;
using Bonsai.Code.Utils;
using Bonsai.Code.Utils.Validation;
using Bonsai.Data.Models;
using Bonsai.Localization;
using Bonsai.Tests.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// User administration: creation, role changes, locking, removal, password reset and demo mode restrictions.
/// </summary>
public class UsersManagerServiceTests
{
    [Fact]
    public async Task Create_adds_a_validated_password_user_with_the_role()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var svc = ts.Get<UsersManagerService>();

        var user = await svc.CreateAsync(Creator("john@test.local", UserRole.Editor));
        await ts.Db.SaveChangesAsync(ct);

        Assert.True(user.IsValidated);
        Assert.Equal(AuthType.Password, user.AuthType);
        Assert.Equal("johntestlocal", user.UserName);

        var userMgr = ts.Get<UserManager<AppUser>>();
        Assert.Equal(["Editor"], await userMgr.GetRolesAsync(user));
        Assert.True(await userMgr.CheckPasswordAsync(user, "secret1"));

        var list = await svc.GetUsersAsync(null);
        var item = Assert.Single(list.Items);
        Assert.Equal(UserRole.Editor, item.Role);
        Assert.Equal("john@test.local", item.Email);
    }

    public static TheoryData<string, string, string, string> InvalidCreations => new()
    {
        { "short", "short", "Password", Texts.Admin_Validation_User_PasswordTooShort },
        { "secret1", "secret2", "PasswordCopy", Texts.Admin_Validation_User_PasswordDoesNotMatch },
    };

    [Theory]
    [MemberData(nameof(InvalidCreations))]
    public async Task Create_validates_the_password(string password, string copy, string key, string message)
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var vm = Creator("a@test.local", UserRole.User);
        vm.Password = password;
        vm.PasswordCopy = copy;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<UsersManagerService>().CreateAsync(vm));

        Assert.Contains(ex.Errors, x => x.Key == key && x.Value == message);
    }

    [Fact]
    public async Task Create_rejects_duplicate_email_and_bad_birthday()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var svc = ts.Get<UsersManagerService>();
        await svc.CreateAsync(Creator("dup@test.local", UserRole.User));
        await ts.Db.SaveChangesAsync(ct);

        var vm = Creator("dup@test.local", UserRole.User);
        vm.Birthday = "31.12.1990";
        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(vm));

        Assert.Contains(ex.Errors, x => x.Key == "Email" && x.Value == Texts.AuthService_Error_EmailAlreadyExists);
        Assert.Contains(ex.Errors, x => x.Key == "Birthday" && x.Value == Texts.Admin_Validation_User_InvalidBirthday);
    }

    [Fact]
    public async Task Update_changes_role_and_details_and_revokes_sessions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var target = await ts.CreateUserAsync(UserRole.User, "target@test.local");
        var targetId = Id(target);
        var svc = ts.Get<UsersManagerService>();
        var stampBefore = (await ts.Db.Users.AsNoTracking().SingleAsync(x => x.Id == targetId, ct)).SecurityStamp;

        var vm = await svc.RequestUpdateAsync(targetId);
        Assert.Equal(UserRole.User, vm.Role);

        vm.Role = UserRole.Editor;
        vm.FirstName = "Changed";
        await svc.UpdateAsync(vm, admin);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var saved = await db.Users.SingleAsync(x => x.Id == targetId, ct);
        Assert.Equal("Changed", saved.FirstName);
        Assert.NotEqual(stampBefore, saved.SecurityStamp);

        var roles = await ts.Get<UserManager<AppUser>>().GetRolesAsync(saved);
        Assert.Equal(["Editor"], roles);
    }

    [Fact]
    public async Task Update_of_self_keeps_the_role()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var svc = ts.Get<UsersManagerService>();

        var vm = await svc.RequestUpdateAsync(Id(admin));
        vm.Role = UserRole.User;
        await svc.UpdateAsync(vm, admin);
        await ts.Db.SaveChangesAsync(ct);

        Assert.Equal(["Admin"], await ts.Get<UserManager<AppUser>>().GetRolesAsync(await ts.Db.Users.SingleAsync(ct)));
    }

    [Fact]
    public async Task Update_locks_and_unlocks_the_user()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var targetId = Id(await ts.CreateUserAsync(UserRole.User));
        var svc = ts.Get<UsersManagerService>();

        var vm = await svc.RequestUpdateAsync(targetId);
        vm.IsLocked = true;
        await svc.UpdateAsync(vm, admin);
        await ts.Db.SaveChangesAsync(ct);

        Assert.Equal(DateTimeOffset.MaxValue, (await ts.Db.Users.AsNoTracking().SingleAsync(x => x.Id == targetId, ct)).LockoutEnd);
        Assert.True((await svc.RequestUpdateAsync(targetId)).IsLocked);

        vm = await svc.RequestUpdateAsync(targetId);
        vm.IsLocked = false;
        await svc.UpdateAsync(vm, admin);
        await ts.Db.SaveChangesAsync(ct);

        Assert.Null((await ts.Db.Users.AsNoTracking().SingleAsync(x => x.Id == targetId, ct)).LockoutEnd);
    }

    [Fact]
    public async Task Update_rejects_an_email_of_another_user_and_unknown_page()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var admin = await ts.CreateUserAsync(UserRole.Admin, "admin@test.local");
        var targetId = Id(await ts.CreateUserAsync(UserRole.User));
        var svc = ts.Get<UsersManagerService>();

        var vm = await svc.RequestUpdateAsync(targetId);
        vm.Email = "admin@test.local";
        vm.PersonalPageId = Guid.NewGuid();

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(vm, admin));

        Assert.Contains(ex.Errors, x => x.Key == "Email" && x.Value == Texts.Admin_Validation_User_EmailExists);
        Assert.Contains(ex.Errors, x => x.Key == "PersonalPageId" && x.Value == Texts.Admin_Pages_NotFound);
    }

    [Fact]
    public async Task Remove_deletes_a_user_without_history()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var targetId = Id(await ts.CreateUserAsync(UserRole.User));
        var svc = ts.Get<UsersManagerService>();

        var info = await svc.RequestRemoveAsync(targetId, admin);
        Assert.True(info.IsFullyDeletable);
        Assert.False(info.IsSelf);

        await svc.RemoveAsync(targetId, admin);

        await using var db = ts.Database.CreateContext();
        Assert.False(await db.Users.AnyAsync(x => x.Id == targetId, ct));
    }

    [Fact]
    public async Task Remove_refuses_self()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var svc = ts.Get<UsersManagerService>();

        var self = await Assert.ThrowsAsync<OperationException>(() => svc.RemoveAsync(Id(admin), admin));
        Assert.Equal(Texts.Admin_Users_CannotRemoveSelfMessage, self.Message);
        Assert.True((await svc.RequestRemoveAsync(Id(admin), admin)).IsSelf);
    }

    [Fact]
    public async Task Remove_refuses_users_with_changes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        await ts.Get<PagesManagerService>().CreateAsync(new Bonsai.Areas.Admin.ViewModels.Pages.PageEditorVM { Title = "By editor", Type = PageType.Other }, editor);
        await ts.Db.SaveChangesAsync(ct);

        using var scope = ts.CreateScope();
        var fresh = scope.ServiceProvider.GetRequiredService<UsersManagerService>();
        Assert.False((await fresh.RequestRemoveAsync(Id(editor), admin)).IsFullyDeletable);
        var ex = await Assert.ThrowsAsync<OperationException>(() => fresh.RemoveAsync(Id(editor), admin));
        Assert.Equal(Texts.Admin_Users_CannotRemoveMessage, ex.Message);
    }

    [Fact]
    public async Task Reset_password_sets_a_new_password_and_unlocks()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var targetId = Id(await ts.CreateUserAsync(UserRole.User));
        var svc = ts.Get<UsersManagerService>();

        await Assert.ThrowsAsync<ValidationException>(() => svc.ResetPasswordAsync(new UserPasswordEditorVM { Id = targetId, Password = "abc", PasswordCopy = "abc" }));

        await svc.ResetPasswordAsync(new UserPasswordEditorVM { Id = targetId, Password = "new-password", PasswordCopy = "new-password" });

        var userMgr = ts.Get<UserManager<AppUser>>();
        var user = await userMgr.FindByIdAsync(targetId);
        Assert.True(await userMgr.CheckPasswordAsync(user, "new-password"));
        Assert.False(await userMgr.CheckPasswordAsync(user, "123456"));
        Assert.Null(user.LockoutEnd);
    }

    [Fact]
    public async Task Users_can_be_filtered_by_role_and_name()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        await ts.CreateUserAsync(UserRole.Admin, "boss@test.local");
        await ts.CreateUserAsync(UserRole.Editor, "writer@test.local");
        await ts.CreateUserAsync(UserRole.Editor, "other@test.local");
        var svc = ts.Get<UsersManagerService>();

        var editors = await svc.GetUsersAsync(new UsersListRequestVM { Roles = [UserRole.Editor], OrderBy = "Email" });
        Assert.Equal(["other@test.local", "writer@test.local"], editors.Items.Select(x => x.Email));

        var search = await svc.GetUsersAsync(new UsersListRequestVM { SearchQuery = "BOSS" });
        Assert.Equal("boss@test.local", Assert.Single(search.Items).Email);
    }

    [Fact]
    public async Task User_without_a_role_is_listed_as_unvalidated()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        await ts.CreateUserAsync(UserRole.Admin, "boss@test.local");
        // registration saves the user before assigning the role
        var result = await ts.Get<UserManager<AppUser>>().CreateAsync(new AppUser
        {
            UserName = "newbie",
            Email = "newbie@test.local",
            FirstName = "New",
            LastName = "Bie",
            MiddleName = ""
        });
        Assert.True(result.Succeeded);
        var svc = ts.Get<UsersManagerService>();

        var all = await svc.GetUsersAsync(new UsersListRequestVM { OrderBy = "Email" });
        Assert.Equal([UserRole.Admin, UserRole.Unvalidated], all.Items.Select(x => x.Role));

        var unvalidated = await svc.GetUsersAsync(new UsersListRequestVM { Roles = [UserRole.Unvalidated] });
        Assert.Equal("newbie@test.local", Assert.Single(unvalidated.Items).Email);
    }

    [Fact]
    public async Task Demo_mode_protects_the_default_admin()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty, configureConfig: c =>
        {
            c.DemoMode.Enabled = true;
            c.DemoMode.CreateDefaultAdmin = true;
        });
        var admin = await ts.CreateUserAsync(UserRole.Admin, "admin@example.com");

        var ex = await Assert.ThrowsAsync<OperationException>(() => ts.Get<UsersManagerService>().RequestUpdateAsync(Id(admin)));
        Assert.Equal(Texts.Admin_ForbiddenInDemoMessage, ex.Message);
    }

    [Fact]
    public async Task Demo_mode_protects_a_configured_default_admin()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty, configureConfig: c =>
        {
            c.DemoMode.Enabled = true;
            c.DemoMode.CreateDefaultAdmin = true;
            c.DemoMode.DefaultAdminEmail = "demo@test.local";
        });
        var admin = await ts.CreateUserAsync(UserRole.Admin, "demo@test.local");

        await Assert.ThrowsAsync<OperationException>(() => ts.Get<UsersManagerService>().RequestUpdateAsync(Id(admin)));
    }

    #region Helpers

    private static string Id(ClaimsPrincipal principal) => principal.FindFirstValue(ClaimTypes.NameIdentifier);

    private static UserCreatorVM Creator(string email, UserRole role)
    {
        return new UserCreatorVM
        {
            Email = email,
            FirstName = "John",
            LastName = "Doe",
            Birthday = "1990.01.01",
            Password = "secret1",
            PasswordCopy = "secret1",
            Role = role
        };
    }

    #endregion
}
