using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WinputLan.Runtime
{
    // Registers and deletes scheduled tasks through the Task Scheduler 2.0 COM API (late bound). The definition is
    // passed in memory: no temporary file and no helper program take part in what a task will run.
    internal static class WindowsTaskScheduler
    {
        private static readonly Guid ServiceClass = new Guid("0F87369F-A4E5-4CFC-BD3E-73E6154572DD");
        private const int CreateOrUpdate = 6;
        private const int LogonInteractiveToken = 3;

        public static bool Register(string name, string xml)
        {
            return WithRootFolder(folder => Release(Call(folder, "RegisterTask", name, xml, CreateOrUpdate, null, null, LogonInteractiveToken, null)));
        }

        public static bool Delete(string name) { return WithRootFolder(folder => Call(folder, "DeleteTask", name, 0)); }

        private static bool WithRootFolder(Action<object> action)
        {
            object service = null, folder = null;
            try
            {
                service = Activator.CreateInstance(Type.GetTypeFromCLSID(ServiceClass, true));
                Call(service, "Connect");
                folder = Call(service, "GetFolder", @"\");
                action(folder);
                return true;
            }
            catch (TargetInvocationException) { return false; }
            catch (COMException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (FileNotFoundException) { return false; }
            finally { Release(folder); Release(service); }
        }

        private static object Call(object target, string name, params object[] args)
        {
            return target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);
        }

        private static void Release(object item)
        {
            if (item != null && Marshal.IsComObject(item)) Marshal.FinalReleaseComObject(item);
        }
    }
}
