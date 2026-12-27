#if !__has_include(<libssh2.h>)
#error "Build the SSH library first: run macOS/Scripts/build-libssh2.sh"
#endif
#include <libssh2.h>
#include <libssh2_sftp.h>
#include <openssl/core_names.h>
#include <openssl/kdf.h>
#include <openssl/params.h>

// Keep libssh2's generic callback casts out of Swift.
typedef struct {
    libssh2_cb_generic *receive;
    libssh2_cb_generic *send;
} sutty_callbacks;

static inline sutty_callbacks sutty_agent_callbacks(
    LIBSSH2_SESSION *session, LIBSSH2_RECV_FUNC(*receive), LIBSSH2_SEND_FUNC(*send))
{
    sutty_callbacks original;
    original.receive = libssh2_session_callback_set2(session, LIBSSH2_CALLBACK_RECV, (libssh2_cb_generic *)receive);
    original.send = libssh2_session_callback_set2(session, LIBSSH2_CALLBACK_SEND, (libssh2_cb_generic *)send);
    return original;
}

static inline void sutty_restore_callbacks(LIBSSH2_SESSION *session, sutty_callbacks original)
{
    libssh2_session_callback_set2(session, LIBSSH2_CALLBACK_RECV, original.receive);
    libssh2_session_callback_set2(session, LIBSSH2_CALLBACK_SEND, original.send);
}

// The key derivation of PPK version 3 files. Apple's own libraries do not have Argon2.
static inline int sutty_argon2(
    const char *variant, const unsigned char *password, size_t password_length, const unsigned char *salt, size_t salt_length,
    unsigned int memory, unsigned int passes, unsigned int lanes, unsigned char *output, size_t output_length)
{
    EVP_KDF *kdf = EVP_KDF_fetch(NULL, variant, NULL);
    EVP_KDF_CTX *context = kdf ? EVP_KDF_CTX_new(kdf) : NULL;
    unsigned int threads = 1;
    OSSL_PARAM parameters[] = {
        OSSL_PARAM_construct_octet_string(OSSL_KDF_PARAM_PASSWORD, (void *)password, password_length),
        OSSL_PARAM_construct_octet_string(OSSL_KDF_PARAM_SALT, (void *)salt, salt_length),
        OSSL_PARAM_construct_uint32(OSSL_KDF_PARAM_ITER, &passes),
        OSSL_PARAM_construct_uint32(OSSL_KDF_PARAM_ARGON2_MEMCOST, &memory),
        OSSL_PARAM_construct_uint32(OSSL_KDF_PARAM_ARGON2_LANES, &lanes),
        OSSL_PARAM_construct_uint32(OSSL_KDF_PARAM_THREADS, &threads),
        OSSL_PARAM_construct_end(),
    };
    int result = context ? EVP_KDF_derive(context, output, output_length, parameters) : 0;
    EVP_KDF_CTX_free(context);
    EVP_KDF_free(kdf);
    return result == 1;
}
