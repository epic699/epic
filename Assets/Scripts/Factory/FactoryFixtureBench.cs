using UnityEngine;

public sealed class FactoryFixtureBench : MonoBehaviour
{
    [SerializeField] FactoryItemSocket traySocket;
    public FactoryItemSocket TraySocket=>traySocket;
}
