import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { RegisterComponent } from './register.component';
import { AuthService } from '../../../core/auth/auth.service';

describe('RegisterComponent', () => {
  let fixture: ComponentFixture<RegisterComponent>;
  let component: RegisterComponent;
  let mockAuthService: jasmine.SpyObj<AuthService>;
  let navigateSpy: jasmine.Spy;

  const validValues = {
    displayName: 'Alice',
    email: 'a@x.com',
    password: 'password1',
    confirmPassword: 'password1'
  };

  beforeEach(async () => {
    mockAuthService = jasmine.createSpyObj('AuthService', ['register']);

    await TestBed.configureTestingModule({
      imports: [RegisterComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuthService }
      ]
    }).compileComponents();

    const router = TestBed.inject(Router);
    navigateSpy = spyOn(router, 'navigate').and.resolveTo(true);

    fixture = TestBed.createComponent(RegisterComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('does not register when form is empty', () => {
    component.submit();
    expect(mockAuthService.register).not.toHaveBeenCalled();
  });

  it('flags mismatched passwords as invalid', () => {
    component.form.setValue({ ...validValues, confirmPassword: 'different!' });
    expect(component.form.errors?.['passwordsMismatch']).toBeTrue();
    component.submit();
    expect(mockAuthService.register).not.toHaveBeenCalled();
  });

  it('registers and navigates to /trainings on success', () => {
    mockAuthService.register.and.returnValue(of(void 0));
    component.form.setValue(validValues);
    component.submit();
    expect(mockAuthService.register).toHaveBeenCalledWith({
      displayName: 'Alice',
      email: 'a@x.com',
      password: 'password1'
    });
    expect(navigateSpy).toHaveBeenCalledWith(['/trainings']);
  });

  it('surfaces server error message on failure', () => {
    const err = new HttpErrorResponse({ error: { message: 'Email taken' }, status: 409 });
    mockAuthService.register.and.returnValue(throwError(() => err));
    component.form.setValue(validValues);
    component.submit();
    expect(component.error()).toBe('Email taken');
    expect(component.loading()).toBeFalse();
    expect(navigateSpy).not.toHaveBeenCalled();
  });

  it('falls back to generic error when response has no message', () => {
    mockAuthService.register.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    component.form.setValue(validValues);
    component.submit();
    expect(component.error()).toContain('Registration failed');
  });
});
