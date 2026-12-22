using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Tizen.Applications;

namespace Tailscale
{
    // Headless half of the package. The TV suspends or ends the UI app when
    // another app opens; a service application keeps running, and with it
    // tailscaled and the forwards that other TV apps connect through.
    sealed class EngineService : ServiceApplication
    {
        public const string AppId = "com.tailscale.tailscale.engine";

        private DiagLog _diag;

        protected override void OnCreate()
        {
            base.OnCreate();
            _diag = new DiagLog(DirectoryInfo.Data, "service");
            _diag.Write("service started");
            _diag.Serve();
            var engine = new Engine(DirectoryInfo.Data,
                new[] { Path.Combine(DirectoryInfo.SharedResource, "tailscaled") }, _diag.Write);
            Task.Run(engine.Run);
        }

        protected override void OnTerminate()
        {
            _diag?.Write("service asked to stop by the TV");
            base.OnTerminate();
        }

        public static void Launch()
        {
            AppControl.SendLaunchRequest(new AppControl
            {
                Operation = AppControlOperations.Default,
                ApplicationId = AppId,
            });
        }

        [DllImport("libcapi-appfw-app-common.so.0")]
        private static extern int app_get_id(out IntPtr id);

        // Both apps of the package start from Tailscale.dll; ask the platform
        // which one this process is.
        public static bool IsThisProcess()
        {
            try
            {
                if (app_get_id(out IntPtr id) == 0 && id != IntPtr.Zero)
                    return Marshal.PtrToStringAnsi(id) == AppId;
            }
            catch { }
            return Environment.GetEnvironmentVariable("AUL_APPID") == AppId;
        }
    }
}
