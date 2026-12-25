using HemoIQ.Data;

namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Signs a test database in as a login for the length of a call. The login lives on the
/// database's own session (<see cref="DatabaseService.Session"/>), so tests running in parallel
/// on other databases are unaffected.
/// </summary>
public static class SessionTestExtensions
{
    public static T As<T>(this DatabaseService db, string login, Func<T> body)
    {
        var previous = db.Session.CurrentLogin;
        try
        {
            db.Session.CurrentLogin = login;
            return body();
        }
        finally
        {
            db.Session.CurrentLogin = previous;
        }
    }

    public static void As(this DatabaseService db, string login, Action body) =>
        db.As(login, () => { body(); return 0; });
}
