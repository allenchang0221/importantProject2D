#if UNITY_EDITOR && UNITY_ANDROID
using System.IO;
using UnityEditor.Android;

public sealed class GoogleCredentialGradleSetup : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 100;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        string properties = Path.Combine(Directory.GetParent(path).FullName, "gradle.properties");
        string text = File.Exists(properties) ? File.ReadAllText(properties) : "";
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(?m)^\s*android\.(useAndroidX|enableJetifier)\s*=.*[\r\n]*", "");
        File.WriteAllText(properties, text + "\nandroid.useAndroidX=true\nandroid.enableJetifier=true\n");
    }
}
#endif