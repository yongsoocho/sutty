#if !__has_include(<libssh2.h>)
#error "Build the SSH library first: run macOS/Scripts/build-libssh2.sh"
#endif
#include <libssh2.h>
#include <libssh2_sftp.h>
