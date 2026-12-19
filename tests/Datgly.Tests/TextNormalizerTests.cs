using Datgly.Core;

namespace Datgly.Tests;

/// <summary>
/// Accent removal for search. The expected values were produced by the earlier version, which used
/// string.Normalize and ICU; the own table must give the same results without ICU.
/// </summary>
public class TextNormalizerTests
{
    [Theory]
    [InlineData("búsqueda", "busqueda", "busqueda")]
    [InlineData("canción", "cancion", "cancion")]
    [InlineData("niño", "nino", "nino")]
    [InlineData("pingüino", "pinguino", "pinguino")]
    [InlineData("árbol", "arbol", "arbol")]
    [InlineData("corazón", "corazon", "corazon")]
    [InlineData("acción", "accion", "accion")]
    [InlineData("Ñandú", "Nandu", "nandu")]
    [InlineData("cigüeña", "ciguena", "ciguena")]
    [InlineData("ÁRBOL", "ARBOL", "arbol")]
    [InlineData("Él", "El", "el")]
    [InlineData("más", "mas", "mas")]
    [InlineData("sí", "si", "si")]
    [InlineData("ação", "acao", "acao")]
    [InlineData("coração", "coracao", "coracao")]
    [InlineData("não", "nao", "nao")]
    [InlineData("você", "voce", "voce")]
    [InlineData("avó", "avo", "avo")]
    [InlineData("pôr", "por", "por")]
    [InlineData("órgão", "orgao", "orgao")]
    [InlineData("maçã", "maca", "maca")]
    [InlineData("até", "ate", "ate")]
    [InlineData("três", "tres", "tres")]
    [InlineData("informação", "informacao", "informacao")]
    [InlineData("AÇÃO", "ACAO", "acao")]
    [InlineData("français", "francais", "francais")]
    [InlineData("garçon", "garcon", "garcon")]
    [InlineData("élève", "eleve", "eleve")]
    [InlineData("fenêtre", "fenetre", "fenetre")]
    [InlineData("où", "ou", "ou")]
    [InlineData("Noël", "Noel", "noel")]
    [InlineData("naïve", "naive", "naive")]
    [InlineData("cœur", "cœur", "cœur")]
    [InlineData("hôpital", "hopital", "hopital")]
    [InlineData("crème brûlée", "creme brulee", "creme brulee")]
    [InlineData("ça", "ca", "ca")]
    [InlineData("ÉLÈVE", "ELEVE", "eleve")]
    [InlineData("Œuvre", "Œuvre", "œuvre")]
    [InlineData("über", "uber", "uber")]
    [InlineData("Mädchen", "Madchen", "madchen")]
    [InlineData("schön", "schon", "schon")]
    [InlineData("Straße", "Straße", "straße")]
    [InlineData("Grüße", "Gruße", "gruße")]
    [InlineData("Ärger", "Arger", "arger")]
    [InlineData("Öl", "Ol", "ol")]
    [InlineData("ÜBER", "UBER", "uber")]
    [InlineData("Fußgänger", "Fußganger", "fußganger")]
    [InlineData("cafe\u0301", "cafe", "cafe")]
    [InlineData("an\u0303o", "ano", "ano")]
    public void RemoveAccents_AndNormalize_MatchTheEarlierVersion(string text, string withoutAccents, string normalized)
    {
        Assert.Equal(withoutAccents, TextNormalizer.RemoveAccents(text));
        Assert.Equal(normalized, TextNormalizer.Normalize(text));
    }

    [Theory]
    [InlineData("La búsqueda de la canción falló por la configuración", "busque cancio config fallo")]
    [InlineData("A informação não foi encontrada na conexão", "conexa encont inform")]
    [InlineData("Le garçon a trouvé l'hôpital près de la fenêtre", "fenetr garcon hopita pres trouve")]
    [InlineData("Die Größe der Straße überprüfen für Fußgänger", "fußgan große straße uberpr")]
    public void Keywords_MatchTheEarlierVersion(string text, string keywords)
    {
        Assert.Equal(keywords, string.Join(' ', TextNormalizer.Keywords(text).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void Search_MatchesWordsWithAndWithoutAccents()
    {
        Assert.Equal(TextNormalizer.Keywords("busqueda cancion configuracion"), TextNormalizer.Keywords("búsqueda canción configuración"));
        Assert.Equal(TextNormalizer.Normalize("Über die Brücke"), TextNormalizer.Normalize("uber die brucke"));
    }

    [Fact]
    public void RemoveAccents_KeepsTextThatIsNotValidUnicode()
    {
        // string.Normalize threw on a lone surrogate; the table leaves it as it is.
        Assert.Equal("a\uD800b", TextNormalizer.RemoveAccents("á\uD800b"));
    }
}
