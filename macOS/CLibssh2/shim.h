#if !__has_include(<libssh2.h>)
#error "Build the SSH library first: run macOS/Scripts/build-libssh2.sh"
#endif
#include <libssh2.h>
#include <libssh2_sftp.h>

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
