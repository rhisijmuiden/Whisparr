using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Test.DiskTests;
using NzbDrone.Windows.Disk;

namespace NzbDrone.Windows.Test.DiskProviderTests
{
    [TestFixture]
    [Platform("Win")]
    public class DiskProviderFixture : DiskProviderFixtureBase<DiskProvider>
    {
        public DiskProviderFixture()
        {
            WindowsOnly();
        }

        [Test]
        public void should_not_open_up_a_folder_with_protected_permissions()
        {
            var folder = new DirectoryInfo(GetTempFilePath());
            folder.Create();

            var security = folder.GetAccessControl();
            security.SetAccessRuleProtection(true, true);
            folder.SetAccessControl(security);

            Subject.SetEveryonePermissions(folder.FullName);

            HasEveryoneRule(folder).Should().BeFalse();
        }

        [Test]
        public void should_give_everyone_access_to_a_folder_with_inherited_permissions()
        {
            var folder = new DirectoryInfo(GetTempFilePath());
            folder.Create();

            Subject.SetEveryonePermissions(folder.FullName);

            HasEveryoneRule(folder).Should().BeTrue();
        }

        private static bool HasEveryoneRule(DirectoryInfo folder)
        {
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);

            return folder.GetAccessControl()
                .GetAccessRules(true, false, typeof(SecurityIdentifier))
                .OfType<FileSystemAccessRule>()
                .Any(rule => rule.IdentityReference.Equals(everyone));
        }

        protected override void SetWritePermissions(string path, bool writable)
        {
            // Remove Write permissions, we're owner and have Delete permissions, so we can still clean it up.

            var owner = WindowsIdentity.GetCurrent().Owner;
            var accessControlType = writable ? AccessControlType.Allow : AccessControlType.Deny;

            if (Directory.Exists(path))
            {
                var directory = new DirectoryInfo(path);
                var ds = directory.GetAccessControl();
                ds.SetAccessRule(new FileSystemAccessRule(owner, FileSystemRights.Write, accessControlType));
                directory.SetAccessControl(ds);
            }
            else
            {
                var file = new FileInfo(path);
                var fs = file.GetAccessControl();
                fs.SetAccessRule(new FileSystemAccessRule(owner, FileSystemRights.Write, accessControlType));
                file.SetAccessControl(fs);
            }
        }
    }
}
