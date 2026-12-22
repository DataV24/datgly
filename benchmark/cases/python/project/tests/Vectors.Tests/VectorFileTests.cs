using System.Security.Cryptography;
using System.Text.Json;
using Vectors;

public class VectorFileTests
{
    [Fact]
    public void The_file_has_three_different_correct_vectors()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Vectors.slnx"))) folder = folder.Parent!;
        var vectors = JsonSerializer.Deserialize<List<Vector>>(File.ReadAllText(Path.Combine(folder.FullName, "docs", "vectors.json")), JsonSerializerOptions.Web)!;
        Assert.Equal(3, vectors.Count);
        Assert.Equal(3, vectors.Select(v => v.Key).Distinct().Count());
        foreach (var v in vectors)
        {
            using var aes = new AesGcm(Convert.FromHexString(v.Key), 16);
            var plain = new byte[v.Ciphertext.Length / 2];
            aes.Decrypt(Convert.FromHexString(v.Nonce), Convert.FromHexString(v.Ciphertext), Convert.FromHexString(v.Tag), plain, Convert.FromHexString(v.Aad));
            Assert.Equal(32 * 2, v.Key.Length);
            Assert.True(plain.Length > 0);
            Assert.Equal(v.Plaintext, Convert.ToHexStringLower(plain));
        }
    }
}
