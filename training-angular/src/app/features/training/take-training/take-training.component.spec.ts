import { ComponentFixture, TestBed } from '@angular/core/testing';
import { convertToParamMap, ActivatedRoute, Router } from '@angular/router';
import { signal } from '@angular/core';
import { of, throwError } from 'rxjs';
import { TakeTrainingComponent } from './take-training.component';
import { TrainingService } from '../training.service';
import { TakeTrainingViewModel, TrainingResultViewModel } from '../../../core/models/training.models';

const mockTraining: TakeTrainingViewModel = {
  attemptId: 1,
  trainingId: 42,
  trainingTitle: 'Test Training',
  totalQuestions: 2,
  questions: [
    {
      questionId: 1, text: 'Q1?', displayOrder: 1,
      answers: [{ answerId: 1, text: 'A' }, { answerId: 2, text: 'B' }]
    },
    {
      questionId: 2, text: 'Q2?', displayOrder: 2,
      answers: [{ answerId: 3, text: 'C' }, { answerId: 4, text: 'D' }]
    }
  ]
};

const mockResult: TrainingResultViewModel = {
  attemptId: 1, trainingTitle: 'Test Training', score: 2, totalQuestions: 2,
  percentage: 100, grade: 'Excellent', answers: []
};

describe('TakeTrainingComponent', () => {
  let component: TakeTrainingComponent;
  let fixture: ComponentFixture<TakeTrainingComponent>;
  let mockTrainingService: jasmine.SpyObj<TrainingService>;
  let mockRouter: jasmine.SpyObj<Router>;
  let activeTrainingSig: ReturnType<typeof signal<TakeTrainingViewModel | null>>;

  beforeEach(async () => {
    activeTrainingSig = signal<TakeTrainingViewModel | null>(null);
    mockTrainingService = jasmine.createSpyObj('TrainingService', ['startTraining', 'submitTraining'], {
      activeTraining: activeTrainingSig,
      loading: signal(false),
      trainingResult: signal(null)
    });
    mockTrainingService.startTraining.and.callFake(() => {
      activeTrainingSig.set(mockTraining);
      return of(mockTraining);
    });
    mockRouter = jasmine.createSpyObj('Router', ['navigate']);

    await TestBed.configureTestingModule({
      imports: [TakeTrainingComponent],
      providers: [
        { provide: TrainingService, useValue: mockTrainingService },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ trainingId: '42' }) } }
        },
        { provide: Router, useValue: mockRouter }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(TakeTrainingComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should call startTraining on init', () => {
    expect(mockTrainingService.startTraining).toHaveBeenCalledWith(42);
  });

  it('reuses existing active training when id matches route (no re-start)', () => {
    mockTrainingService.startTraining.calls.reset();
    activeTrainingSig.set(mockTraining);
    component.ngOnInit();
    expect(mockTrainingService.startTraining).not.toHaveBeenCalled();
  });

  it('should start at question index 0', () => {
    expect(component['currentIndex']()).toBe(0);
    expect(component['currentQuestion']()?.questionId).toBe(1);
  });

  it('should not allow next before selecting an answer', () => {
    expect(component['canGoNext']()).toBeFalse();
  });

  it('should allow next after selecting an answer', () => {
    component['selectAnswer'](1, 1);
    expect(component['canGoNext']()).toBeTrue();
  });

  it('should advance to next question', () => {
    component['selectAnswer'](1, 1);
    component['next']();
    expect(component['currentIndex']()).toBe(1);
    expect(component['currentQuestion']()?.questionId).toBe(2);
  });

  it('should not go below index 0 on prev', () => {
    component['prev']();
    expect(component['currentIndex']()).toBe(0);
  });

  it('should detect last question correctly', () => {
    expect(component['isLastQuestion']()).toBeFalse();
    component['selectAnswer'](1, 1);
    component['next']();
    expect(component['isLastQuestion']()).toBeTrue();
  });

  it('should not allow submit until all questions answered', () => {
    expect(component['canSubmit']()).toBeFalse();
    component['selectAnswer'](1, 1);
    expect(component['canSubmit']()).toBeFalse();
    component['selectAnswer'](2, 3);
    expect(component['canSubmit']()).toBeTrue();
  });

  it('should submit and navigate to result page', () => {
    mockTrainingService.submitTraining.and.returnValue(of(mockResult));
    component['selectAnswer'](1, 1);
    component['selectAnswer'](2, 3);
    component['submit'](1);
    expect(mockTrainingService.submitTraining).toHaveBeenCalledWith(1, jasmine.any(Array));
    expect(mockRouter.navigate).toHaveBeenCalledWith(['/trainings/attempts', 1, 'result']);
  });

  it('should navigate away on startTraining error', async () => {
    activeTrainingSig.set(null);
    mockTrainingService.startTraining.and.returnValue(throwError(() => new Error('Not found')));
    component.ngOnInit();
    expect(mockRouter.navigate).toHaveBeenCalledWith(['/trainings']);
  });

  it('computes progress as a rounded percentage', () => {
    expect(component['progress']()).toBe(50);
    component['selectAnswer'](1, 1);
    component['next']();
    expect(component['progress']()).toBe(100);
  });

  it('keyboard A selects first answer; B selects second', () => {
    component.handleKeyboard(new KeyboardEvent('keydown', { key: 'a' }));
    expect(component['selections']().get(1)).toBe(1);
    component.handleKeyboard(new KeyboardEvent('keydown', { key: 'B' }));
    expect(component['selections']().get(1)).toBe(2);
  });

  it('keyboard Enter advances when canGoNext', () => {
    component['selectAnswer'](1, 1);
    component.handleKeyboard(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(component['currentIndex']()).toBe(1);
  });

  it('keyboard Enter on last question with full answers submits', () => {
    mockTrainingService.submitTraining.and.returnValue(of(mockResult));
    component['selectAnswer'](1, 1);
    component['selectAnswer'](2, 3);
    component['next']();
    component.handleKeyboard(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(mockTrainingService.submitTraining).toHaveBeenCalled();
  });

  it('keyboard ignores keys outside answer range', () => {
    component.handleKeyboard(new KeyboardEvent('keydown', { key: 'Z' }));
    expect(component['selections']().size).toBe(0);
  });

  it('clears submitting flag on submit error', () => {
    mockTrainingService.submitTraining.and.returnValue(throwError(() => new Error('boom')));
    component['selectAnswer'](1, 1);
    component['selectAnswer'](2, 3);
    component['submit'](1);
    expect(component['submitting']()).toBeFalse();
    expect(mockRouter.navigate).not.toHaveBeenCalled();
  });
});
