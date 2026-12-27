using UnityEngine;

public sealed class TrafficSignData : MonoBehaviour
{
    [SerializeField] private string signCode;
    [SerializeField] private string signName;
    [SerializeField] private string category;
    [SerializeField] private Texture2D associatedTexture;

    public string SignCode { get { return signCode; } }
    public string SignName { get { return signName; } }
    public string Category { get { return category; } }
    public Texture2D AssociatedTexture { get { return associatedTexture; } }

    public void Configure(string code, string name, string signCategory, Texture2D texture)
    {
        signCode = code;
        signName = name;
        category = signCategory;
        associatedTexture = texture;
    }
}
