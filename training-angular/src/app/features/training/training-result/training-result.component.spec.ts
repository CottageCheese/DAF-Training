import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { of, throwError } from 'rxjs';
import { TrainingResultComponent } from './training-result.component';
import { TrainingService } from '../training.service';
import { TrainingResultViewModel } from '../../../core/models/training.models';

const makeResult = (overrides: Partial<TrainingResultViewModel> = {}): TrainingResultViewModel => ({
  attemptId: 42,
  trainingTitle: 'T',
  score: 8,
  totalQuestions: 10,
  percentage: 80,
  grade: 'A',
  answers: [
    { questionText: 'Q1', selectedAnswerText: 'a', correctAnswerText: 'a', isCorrect: true },
    { questionText: 'Q2', selectedAnswerText: 'b', correctAnswerText: 'c', isCorrect: false }
  ],
  ...overrides
});

function configure(options: {
  attemptId: string;
  cached: TrainingResultViewModel | null;
  fetch?: () => ReturnType<TrainingService['getResult']>;
}): {
  fixture: ComponentFixture<TrainingResultComponent>;
  component: TrainingResultComponent;
  service: jasmine.SpyObj<TrainingService>;
} {
  const service = jasmine.createSpyObj<TrainingService>('TrainingService', ['getResult'], {
    trainingResult: signal(options.cached)
  });
  if (options.fetch) {
    service.getResult.and.callFake(options.fetch);
  }

  TestBed.resetTestingModule();
  TestBed.configureTestingModule({
    imports: [TrainingResultComponent],
    providers: [
      provideRouter([]),
      { provide: TrainingService, useValue: service },
      {
        provide: ActivatedRoute,
        useValue: { snapshot: { paramMap: { get: (_: string) => options.attemptId } } }
      }
    ]
  });

  const fixture = TestBed.createComponent(TrainingResultComponent);
  fixture.detectChanges();
  return { fixture, component: fixture.componentInstance, service };
}

describe('TrainingResultComponent', () => {
  it('uses cached result when attemptId matches', () => {
    const cached = makeResult({ attemptId: 42 });
    const { component, service } = configure({ attemptId: '42', cached });
    expect(component['result']()).toBe(cached);
    expect(component['loading']()).toBeFalse();
    expect(service.getResult).not.toHaveBeenCalled();
  });

  it('fetches result when cache is empty', () => {
    const fetched = makeResult({ attemptId: 7, percentage: 60 });
    const { component, service } = configure({
      attemptId: '7',
      cached: null,
      fetch: () => of(fetched)
    });
    expect(service.getResult).toHaveBeenCalledWith(7);
    expect(component['result']()).toBe(fetched);
    expect(component['loading']()).toBeFalse();
  });

  it('fetches when cached attemptId does not match route', () => {
    const cached = makeResult({ attemptId: 1 });
    const fetched = makeResult({ attemptId: 99 });
    const { component, service } = configure({
      attemptId: '99',
      cached,
      fetch: () => of(fetched)
    });
    expect(service.getResult).toHaveBeenCalledWith(99);
    expect(component['result']()).toBe(fetched);
  });

  it('clears loading on fetch error', () => {
    const { component } = configure({
      attemptId: '5',
      cached: null,
      fetch: () => throwError(() => new Error('boom'))
    });
    expect(component['result']()).toBeNull();
    expect(component['loading']()).toBeFalse();
  });

  it('dashOffset reflects percentage', () => {
    const { component } = configure({ attemptId: '42', cached: makeResult({ percentage: 100 }) });
    expect(component['dashOffset']()).toBeCloseTo(0, 5);
  });

  it('dashOffset equals circumference when no result', () => {
    const { component } = configure({
      attemptId: '5',
      cached: null,
      fetch: () => throwError(() => new Error('boom'))
    });
    expect(component['dashOffset']()).toBeCloseTo(component['circumference'], 5);
  });
});
