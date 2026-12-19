#if UNITY_EDITOR && UNITY_ANDROID
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor.Android;

public sealed class GoogleCredentialGradleSetup : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 100;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        string properties = Path.Combine(Directory.GetParent(path).FullName, "gradle.properties");
        string text = File.Exists(properties) ? File.ReadAllText(properties) : "";
        text = Regex.Replace(
            text,
            @"(?m)^\s*(android\.(useAndroidX|enableJetifier)|org\.gradle\.(daemon|parallel|caching|configureondemand|jvmargs))\s*=.*[\r\n]*",
            "");
        text = text.TrimEnd('\r', '\n');
        string additions =
            "\nandroid.useAndroidX=true" +
            "\nandroid.enableJetifier=true" +
            "\norg.gradle.daemon=true" +
            "\norg.gradle.parallel=true" +
            "\norg.gradle.caching=true" +
            "\norg.gradle.configureondemand=true" +
            "\norg.gradle.jvmargs=-Xmx4096m -XX:MaxMetaspaceSize=1024m -Dfile.encoding=UTF-8\n";
        File.WriteAllText(properties, text + additions);
    }
}
#endif