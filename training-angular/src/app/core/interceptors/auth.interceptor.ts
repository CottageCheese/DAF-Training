import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { TokenStorageService } from '../auth/token-storage.service';

function isAuthEndpoint(url: string): boolean {
  // Resolve against the current origin so relative URLs (e.g. '/api/auth/login')
  // parse correctly without throwing. Absolute URLs keep their original origin.
  try {
    const parsed = new URL(url, window.location.origin);
    return parsed.pathname.startsWith('/api/auth/');
  } catch {
    return false;
  }
}

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const tokenStorage = inject(TokenStorageService);
  const authService = inject(AuthService);

  // Never intercept auth endpoints — avoid infinite refresh loops. Match on
  // the parsed pathname rather than `includes('/api/auth/')` so an unrelated
  // host with that substring in its URL (e.g. a misconfigured redirect or a
  // query string containing the path) can't trick the interceptor into
  // skipping its bearer-token / refresh logic.
  if (isAuthEndpoint(req.url)) {
    return next(req);
  }

  const sendWithToken = (token: string) =>
    next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));

  // Proactive refresh: token already expired before sending
  if (tokenStorage.isAccessTokenExpired()) {
    return authService.refreshTokens().pipe(
      switchMap(() => sendWithToken(tokenStorage.getAccessToken()!))
    );
  }

  // Reactive refresh: send request, retry once on 401
  return sendWithToken(tokenStorage.getAccessToken()!).pipe(
    catchError((err: HttpErrorResponse) => {
      if (err.status === 401) {
        return authService.refreshTokens().pipe(
          switchMap(() => sendWithToken(tokenStorage.getAccessToken()!))
        );
      }
      return throwError(() => err);
    })
  );
};
