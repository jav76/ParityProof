using ParityProof.Engine.IO;

namespace ParityProof.Engine.Tests;

public sealed class FlatpakSandboxTests
{
    // Taken from a sandbox with access to the home folder, /media, /run/media and /mnt.
    private static readonly string[] _mounts =
    [
        "4478 4348 0:334 /newroot / rw,nosuid,nodev,relatime - tmpfs tmpfs rw,uid=1000,gid=1000",
        "4550 4478 8:18 /home/user/.var/app/io.github.jav76.ParityProof /var rw,relatime master:1 - ext4 /dev/sdb2 rw",
        "4551 4478 8:18 /home/user/.var/app/io.github.jav76.ParityProof/cache/tmp /var/tmp rw master:1 - ext4 /dev/sdb2 rw",
        "4554 4478 0:61 /.flatpak/io.github.jav76.ParityProof/tmp /tmp rw,relatime master:442 - tmpfs tmpfs rw",
        "4555 4478 8:18 /home/user /home/user rw,relatime master:1 - ext4 /dev/sdb2 rw",
        "4556 4555 0:340 / /home/user/.local/share/flatpak rw,relatime - tmpfs tmpfs rw,mode=755",
        "4557 4555 8:18 /home/user/.var/app/io.github.jav76.ParityProof /home/user/.var/app/io.github.jav76.ParityProof rw - ext4 /dev/sdb2 rw",
        "4558 4478 8:18 /media /media rw,relatime master:1 - ext4 /dev/sdb2 rw",
        "4559 4558 259:3 / /media/user/EOS\\040DIGITAL rw,relatime master:1227 - exfat /dev/sdc1 rw",
        "4560 4478 0:26 /media /run/media rw,relatime master:5 - tmpfs tmpfs rw,mode=755",
        "4561 4560 259:4 / /run/media/user/SSD rw,relatime master:1300 - ext4 /dev/sdd1 rw",
    ];

    [LinuxTheory]
    [InlineData("/data/photos", true)]
    [InlineData("/srv", true)]
    [InlineData("/home/other/photos", true)]
    [InlineData("/home/user2", true)]
    [InlineData("/tmp", true)]
    [InlineData("/tmp/backup", true)]
    [InlineData("/var/tmp/backup", true)]
    [InlineData("/home/user/.local/share/flatpak/backup", true)]
    [InlineData("/home/user/Pictures", false)]
    [InlineData("/home/user/.var/app/io.github.jav76.ParityProof/data", false)]
    [InlineData("/media/user/EOS DIGITAL/DCIM", false)]
    [InlineData("/media/user/UNPLUGGED", false)]
    [InlineData("/run/media/user/SSD", false)]
    [InlineData("/run/media/user/UNPLUGGED", false)]
    public void IsOnPrivateMount_IsTrueForFoldersTheComputerDoesNotHave(string path, bool expected)
    {
        Assert.Equal(expected, FlatpakSandbox.IsOnPrivateMount(path, _mounts));
    }

    [LinuxFact]
    public void IsOnPrivateMount_IsTrueForRemovableDrivesTheSandboxStartedWithout()
    {
        Assert.True(FlatpakSandbox.IsOnPrivateMount("/run/media/user/SSD", _mounts[..^2]));
    }

    [LinuxFact]
    public void IsOnPrivateMount_LooksAtTheLastMountOnAFolder()
    {
        const string GRANTED_TEMP_FOLDER = "4570 4478 8:18 /var/tmp /var/tmp rw,relatime master:1 - ext4 /dev/sdb2 rw";

        Assert.False(FlatpakSandbox.IsOnPrivateMount("/var/tmp/backup", [.. _mounts, GRANTED_TEMP_FOLDER]));
    }

    [Fact]
    public void KeepsToItself_IsFalseOutsideFlatpak()
    {
        Assert.False(FlatpakSandbox.KeepsToItself("/data/photos"));
        Assert.False(FlatpakSandbox.KeepsToItself(null));
    }
}
