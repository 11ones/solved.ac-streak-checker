using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SolvedStreak
{
    public sealed class Vacation { public string fromDay { get; set; } }
    public sealed class Activity
    {
        public bool? countedToday { get; set; }
        public int? currentStreak { get; set; }
        public Vacation vacation { get; set; }

        public static Activity Read(string json)
        {
            var data = new JavaScriptSerializer().Deserialize<Activity>(json);
            if (data == null || !data.countedToday.HasValue || !(data.currentStreak >= 0))
                throw new InvalidDataException("활동 기록의 형식이 변경되었습니다.");
            return data;
        }
    }

    // Visit the public profile normally. Read only the activity response for this handle.
    // No API credentials or browser profile from another application are used.
    internal sealed class ProfileReader
    {
        readonly Control owner;
        readonly string cache;
        public ProfileReader(Control owner, string cache) { this.owner = owner; this.cache = cache; }
        public static string Profile(string handle) { return "https://solved.ac/ko/u/" + Uri.EscapeDataString(handle); }

        // Observe the JSON already loaded by the public calendar in this document.
        // Clone fetch responses so reading them here does not consume the site's stream.
        static string ObserveCalendar(string profile, string handle)
        {
            var json = new JavaScriptSerializer();
            return @"((profileUrl, activityPath) => {
                if (window !== window.top || (location.origin + location.pathname).toLowerCase() !== profileUrl.toLowerCase()) return;
                const matches = value => {
                    try {
                        const u = new URL(value, location.href);
                        return u.origin === location.origin &&
                            decodeURIComponent(u.pathname).toLowerCase() === activityPath;
                    } catch { return false; }
                };
                const report = (status, data) => window.chrome.webview.postMessage({
                    status, countedToday: data?.countedToday,
                    currentStreak: data?.currentStreak, vacation: data?.vacation ?? null
                });
                const originalFetch = window.fetch;
                window.fetch = async function(...args) {
                    const response = await originalFetch.apply(this, args);
                    if (matches(response.url)) {
                        if (response.ok) response.clone().json().then(d => report(200, d), () => report(200, null));
                        else report(response.status, null);
                    }
                    return response;
                };
                const send = XMLHttpRequest.prototype.send;
                XMLHttpRequest.prototype.send = function(...args) {
                    this.addEventListener('load', () => {
                        if (!matches(this.responseURL)) return;
                        try {
                            report(this.status, this.responseType === 'json' ? this.response : JSON.parse(this.responseText));
                        } catch { report(this.status, null); }
                    }, {once: true});
                    return send.apply(this, args);
                };
            })(" + json.Serialize(profile) + "," +
                json.Serialize(("/api/v4/users/" + handle + "/activity/days").ToLowerInvariant()) + ");";
        }

        public async Task<Activity> Fetch(string handle, CancellationToken token)
        {
            using (var browser = new WebView2())
            {
                browser.CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = cache };
                browser.SetBounds(-1050, 0, 1024, 768);
                browser.TabStop = false;
                owner.Controls.Add(browser);
                var reply = new TaskCompletionSource<Activity>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (token.Register(() => reply.TrySetCanceled()))
                {
                    Task init = browser.EnsureCoreWebView2Async();
                    if (await Task.WhenAny(init, reply.Task) != init) return await reply.Task;
                    await init;
                    token.ThrowIfCancellationRequested();
                    var core = browser.CoreWebView2;
                    core.Settings.AreDevToolsEnabled = false;
                    core.NewWindowRequested += (s, e) => e.Handled = true;
                    core.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
                    core.WebMessageReceived += (s, e) =>
                    {
                        Uri source;
                        if (reply.Task.IsCompleted || !Uri.TryCreate(e.Source, UriKind.Absolute, out source) ||
                            !String.Equals(source.GetLeftPart(UriPartial.Path), Profile(handle), StringComparison.OrdinalIgnoreCase)) return;
                        try
                        {
                            var payload = e.WebMessageAsJson;
                            var fields = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(payload);
                            int code = Convert.ToInt32(fields["status"]);
                            if (code != 200) throw new InvalidDataException(HttpError(code));
                            reply.TrySetResult(Activity.Read(payload));
                        }
                        catch (Exception ex) { reply.TrySetException(ex); }
                    };
                    core.NavigationCompleted += (s, e) =>
                    {
                        if (e.HttpStatusCode >= 400)
                            reply.TrySetException(new InvalidDataException(HttpError(e.HttpStatusCode)));
                        else if (!e.IsSuccess)
                            reply.TrySetException(new IOException("인터넷 연결과 solved.ac 상태를 확인하세요."));
                    };
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(ObserveCalendar(Profile(handle), handle));
                    token.ThrowIfCancellationRequested();
                    core.Navigate(Profile(handle));
                    return await reply.Task;
                }
            }
        }
        static string HttpError(int status)
        {
            if (status == 404) return "해당 닉네임의 프로필을 찾을 수 없습니다.";
            if (status == 429) return "요청이 많습니다. 잠시 후 다시 시도하세요.";
            return "solved.ac 응답 오류 (HTTP " + status + ")";
        }
    }
}
