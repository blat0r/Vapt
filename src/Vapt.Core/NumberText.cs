namespace Vapt.Core;

/// <summary>Separa a pontuação dos algarismos, para cada parte ter o próprio alinhamento de números.</summary>
public static class NumberText
{
    public static IEnumerable<(string Text, bool Punctuation)> Split(string value)
    {
        var start = 0;
        for (var i = 1; i <= value.Length; i++)
        {
            var punctuation = value[start] is ',' or '.';
            if (i == value.Length || (value[i] is ',' or '.') != punctuation)
            {
                yield return (value[start..i], punctuation);
                start = i;
            }
        }
    }
}
