namespace VM;

/// <summary>Загрузчик .ter файлов в ROM.</summary>
public static class Loader
{
    /// <summary>Загрузить .ter файл в ROM, начиная с адреса 0.</summary>
    public static void Load(string path, Memory memory)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int nTrytes = bytes.Length / 2;
        for (int i = 0; i < nTrytes; i++)
        {
            ushort storage = (ushort)(bytes[i * 2] | (bytes[i * 2 + 1] << 8));
            int tryteVal = TritMath.StorageToTryte(storage);
            memory.WriteRom(i, tryteVal);
        }
    }

    /// <summary>Загрузить .ter из массива байт.</summary>
    public static void LoadFromBytes(byte[] bytes, Memory memory, int offset = 0)
    {
        int nTrytes = bytes.Length / 2;
        for (int i = 0; i < nTrytes; i++)
        {
            ushort storage = (ushort)(bytes[i * 2] | (bytes[i * 2 + 1] << 8));
            memory.WriteRom(offset + i, TritMath.StorageToTryte(storage));
        }
    }
}
