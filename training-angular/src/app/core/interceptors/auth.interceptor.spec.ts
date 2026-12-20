import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors, HttpClient, withXhr, HttpErrorResponse } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { authInterceptor } from './auth.interceptor';
import { TokenStorageService } from '../auth/token-storage.service';
import { AuthService } from '../auth/auth.service';
import { AuthResponse } from '../models/auth.models';

describe('authInterceptor', () => {
  let httpMock: HttpTestingController;
  let http: HttpClient;
  let mockStorage: jasmine.SpyObj<TokenStorageService>;
  let mockAuthService: jasmine.SpyObj<AuthService>;

  beforeEach(() => {
    mockStorage = jasmine.createSpyObj('TokenStorageService', [
      'getAccessToken', 'isAccessTokenExpired', 'getRefreshToken', 'saveTokens', 'clear'
    ]);
    mockAuthService = jasmine.createSpyObj('AuthService', ['refreshTokens', 'logout']);
    mockStorage.isAccessTokenExpired.and.returnValue(false);
    mockStorage.getAccessToken.and.returnValue('valid_token');

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withXhr(), withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: TokenStorageService, useValue: mockStorage },
        { provide: AuthService, useValue: mockAuthService },
        { provide: Router, useValue: jasmine.createSpyObj('Router', ['navigate', 'createUrlTree']) }
      ]
    });

    httpMock = TestBed.inject(HttpTestingController);
    http = TestBed.inject(HttpClient);
  });

  afterEach(() => httpMock.verify());

  it('should attach Authorization header to API requests', () => {
    http.get('/api/trainings').subscribe();
    const req = httpMock.expectOne('/api/trainings');
    expect(req.request.headers.get('Authorization')).toBe('Bearer valid_token');
    req.flush([]);
  });

  it('should NOT attach Authorization header to /api/auth/ endpoints', () => {
    http.post('/api/auth/login', {}).subscribe();
    const req = httpMock.expectOne('/api/auth/login');
    expect(req.request.headers.has('Authorization')).toBeFalse();
    req.flush({});
  });

  it('should NOT attach Authorization header to /api/auth/register', () => {
    http.post('/api/auth/register', {}).subscribe();
    const req = httpMock.expectOne('/api/auth/register');
    expect(req.request.headers.has('Authorization')).toBeFalse();
    req.flush({});
  });

  it('proactively refreshes when access token expired before send', () => {
    mockStorage.isAccessTokenExpired.and.returnValue(true);
    const accessTokens = ['fresh_token'];
    mockStorage.getAccessToken.and.callFake(() => accessTokens.shift() ?? 'fresh_token');
    mockAuthService.refreshTokens.and.returnValue(of({ accessToken: 'fresh_token', refreshToken: 'r', accessTokenExpiresAt: '', user: null as never } as unknown as AuthResponse));

    http.get('/api/trainings').subscribe();

    expect(mockAuthService.refreshTokens).toHaveBeenCalled();
    const req = httpMock.expectOne('/api/trainings');
    expect(req.request.headers.get('Authorization')).toBe('Bearer fresh_token');
    req.flush([]);
  });

  it('retries once with new token after 401', () => {
    const tokens = ['stale_token', 'new_token'];
    mockStorage.getAccessToken.and.callFake(() => tokens.shift() ?? 'new_token');
    mockAuthService.refreshTokens.and.returnValue(of({ accessToken: 'new_token' } as unknown as AuthResponse));

    http.get('/api/trainings').subscribe();

    const first = httpMock.expectOne('/api/trainings');
    expect(first.request.headers.get('Authorization')).toBe('Bearer stale_token');
    first.flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(mockAuthService.refreshTokens).toHaveBeenCalled();
    const retry = httpMock.expectOne('/api/trainings');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer new_token');
    retry.flush([]);
  });

  it('propagates non-401 errors without refreshing', () => {
    let captured: HttpErrorResponse | null = null;
    http.get('/api/trainings').subscribe({ error: (e) => (captured = e) });

    const req = httpMock.expectOne('/api/trainings');
    req.flush('server down', { status: 500, statusText: 'Server Error' });

    expect(mockAuthService.refreshTokens).not.toHaveBeenCalled();
    expect(captured!.status).toBe(500);
  });

  it('surfaces refresh failure during reactive 401 handling', () => {
    mockAuthService.refreshTokens.and.returnValue(throwError(() => new Error('refresh dead')));
    let captured: unknown = null;
    http.get('/api/trainings').subscribe({ error: (e) => (captured = e) });

    const req = httpMock.expectOne('/api/trainings');
    req.flush(null, { status: 401, statusText: 'Unauthorized' });

    expect((captured as Error).message).toBe('refresh dead');
  });
});
