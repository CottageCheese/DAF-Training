import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { LoginComponent } from './login.component';
import { AuthService } from '../../../core/auth/auth.service';

describe('LoginComponent', () => {
  let fixture: ComponentFixture<LoginComponent>;
  let component: LoginComponent;
  let mockAuthService: jasmine.SpyObj<AuthService>;
  let navigateSpy: jasmine.Spy;

  beforeEach(async () => {
    mockAuthService = jasmine.createSpyObj('AuthService', ['login']);

    await TestBed.configureTestingModule({
      imports: [LoginComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuthService }
      ]
    }).compileComponents();

    const router = TestBed.inject(Router);
    navigateSpy = spyOn(router, 'navigate').and.resolveTo(true);

    fixture = TestBed.createComponent(LoginComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('does not call login when form is invalid', () => {
    component.submit();
    expect(mockAuthService.login).not.toHaveBeenCalled();
    expect(component.form.get('email')?.touched).toBeTrue();
    expect(component.form.get('password')?.touched).toBeTrue();
  });

  it('calls login and navigates to /trainings on success', () => {
    mockAuthService.login.and.returnValue(of(void 0));
    component.form.setValue({ email: 'u@x.com', password: 'pw' });
    component.submit();
    expect(mockAuthService.login).toHaveBeenCalledWith({ email: 'u@x.com', password: 'pw' });
    expect(navigateSpy).toHaveBeenCalledWith(['/trainings']);
  });

  it('shows server error message on failure', () => {
    const err = new HttpErrorResponse({ error: { message: 'Bad creds' }, status: 401 });
    mockAuthService.login.and.returnValue(throwError(() => err));
    component.form.setValue({ email: 'u@x.com', password: 'pw' });
    component.submit();
    expect(component.error()).toBe('Bad creds');
    expect(component.loading()).toBeFalse();
    expect(navigateSpy).not.toHaveBeenCalled();
  });

  it('falls back to generic error when response has no message', () => {
    mockAuthService.login.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    component.form.setValue({ email: 'u@x.com', password: 'pw' });
    component.submit();
    expect(component.error()).toContain('Login failed');
    expect(component.loading()).toBeFalse();
  });
});
