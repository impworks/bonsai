using Bonsai.Data;
using Bonsai.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace Bonsai.Tests.Unit.Helpers;

/// <summary>
/// Titles of the demo family in the Seeded template (src/Bonsai/Data/Utils/Seed/SeedData.cs).
/// </summary>
public static class SeedPages
{
    public const string Root = "Иванов Иван Петрович";
    public const string Father = "Иванов Петр Михайлович";
    public const string Mother = "Иванова Екатерина Валерьевна";
    public const string Stepfather = "Михайлов Олег Евгеньевич";
    public const string Wife = "Семенова Анна Николаевна";
    public const string Son = "Семенов Евгений Иванович";
    public const string Daughter = "Семенова Екатерина Ивановна";
    public const string FatherInLaw = "Семенов Николай Вадимович";
    public const string MotherInLaw = "Семенова Ирина Алексеевна";
    public const string Wedding = "Свадьба Ивана Иванова и Анны Семеновой";
    public const string Cat = "Барсик";
    public const string Vacation = "Отпуск 2015";
    public const string Greece = "Греция";

    /// <summary>
    /// Media key of the seeded photo with a fixed ID (referenced from SampleDescription.md).
    /// </summary>
    public const string TaggedPhotoKey = "IudAHOc84EmQ3YyDpnU8Dw";

    /// <summary>
    /// Finds a page by its exact title.
    /// </summary>
    public static async Task<Page> GetAsync(AppDbContext db, string title)
    {
        return await db.Pages.AsNoTracking().SingleAsync(x => x.Title == title);
    }

    /// <summary>
    /// Returns the ID of a page by its exact title.
    /// </summary>
    public static async Task<Guid> IdAsync(AppDbContext db, string title)
    {
        return await db.Pages.Where(x => x.Title == title).Select(x => x.Id).SingleAsync();
    }
}
