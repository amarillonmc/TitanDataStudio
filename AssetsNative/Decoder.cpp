#include <memory>
#include <stdexcept>
#include "tea.h"
#include "3way.h"
#include "cast.h"
#include "rc5.h"
#include "rc6.h"
#include "mars.h"
#include "idea.h"
#include "gost.h"

using CryptoPP::BlockCipher;
using CryptoPP::byte;

static std::unique_ptr<BlockCipher> makeCipher(byte kind, const byte* key)
{
    std::unique_ptr<BlockCipher> cipher;
    switch (kind & 7)
    {
        case 0: cipher.reset(new CryptoPP::TEA::Decryption()); break;
        case 1: cipher.reset(new CryptoPP::ThreeWay::Decryption()); break;
        case 2: cipher.reset(new CryptoPP::CAST128::Decryption()); break;
        case 3: cipher.reset(new CryptoPP::RC5::Decryption()); break;
        case 4: cipher.reset(new CryptoPP::RC6::Decryption()); break;
        case 5: cipher.reset(new CryptoPP::MARS::Decryption()); break;
        case 6: cipher.reset(new CryptoPP::IDEA::Decryption()); break;
        case 7: cipher.reset(new CryptoPP::GOST::Decryption()); break;
    }
    cipher->SetKey(key, cipher->DefaultKeyLength());
    return cipher;
}

static void decrypt(BlockCipher& cipher, byte* data, size_t length)
{
    const size_t stride = cipher.BlockSize();
    for (size_t pos = 0; pos + stride <= length; pos += stride)
        cipher.ProcessBlock(data + pos);
}

// The caller owns the buffer. The decoded BMD payload starts at offset 34.
extern "C" __declspec(dllexport) int __cdecl DecodeModel14(byte* data, int size)
{
    if (!data || size < 34) return 0;
    try
    {
        const size_t length = static_cast<size_t>(size) - 34;
        static const byte key[] = "webzen#@!01webzen#@!01webzen#@!0";
        auto outer = makeCipher(data[1], key);
        const size_t window = (1024 / outer->BlockSize()) * outer->BlockSize();
        if (length > 4 * window) decrypt(*outer, data + 2 + length / 2, window);
        if (length > window)
        {
            decrypt(*outer, data + size - window, window);
            decrypt(*outer, data + 2, window);
        }
        auto inner = makeCipher(data[0], data + 2);
        decrypt(*inner, data + 34, length);
        return 1;
    }
    catch (...) { return 0; }
}
