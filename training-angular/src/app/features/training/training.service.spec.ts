import { TestBed } from "@angular/core/testing";
import { provideHttpClient, withXhr } from "@angular/common/http";
import {
  provideHttpClientTesting,
  HttpTestingController,
} from "@angular/common/http/testing";
import { TrainingService } from "./training.service";
import {
  TrainingListViewModel,
  TakeTrainingViewModel,
  TrainingResultViewModel,
  QuestionAnswerSelection,
} from "../../core/models/training.models";

const mockTrainings: TrainingListViewModel[] = [
  {
    id: 1,
    title: "Test Training",
    description: "A description",
    questionCount: 3,
    attemptCount: 5,
    createdAt: "2025-01-01T00:00:00Z",
  },
];

const mockTakeTraining: TakeTrainingViewModel = {
  attemptId: 10,
  trainingId: 1,
  trainingTitle: "Test Training",
  totalQuestions: 2,
  questions: [
    {
      questionId: 1,
      text: "Q1?",
      displayOrder: 1,
      answers: [
        { answerId: 1, text: "A" },
        { answerId: 2, text: "B" },
      ],
    },
    {
      questionId: 2,
      text: "Q2?",
      displayOrder: 2,
      answers: [
        { answerId: 3, text: "C" },
        { answerId: 4, text: "D" },
      ],
    },
  ],
};

const mockResult: TrainingResultViewModel = {
  attemptId: 10,
  trainingTitle: "Test Training",
  score: 2,
  totalQuestions: 2,
  percentage: 100,
  grade: "Excellent",
  answers: [],
};

describe("TrainingService", () => {
  let service: TrainingService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [TrainingService, provideHttpClient(withXhr()), provideHttpClientTesting()],
    });
    service = TestBed.inject(TrainingService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  describe("loadTrainings()", () => {
    it("should load trainings and update signal", () => {
      service.loadTrainings();

      const req = httpMock.expectOne(
        (r) => r.url.includes("/api/trainings") && r.method === "GET",
      );
      req.flush(mockTrainings);

      expect(service.trainings()).toEqual(mockTrainings);
      expect(service.loading()).toBeFalse();
    });

    it("should set error and stop loading on failure", () => {
      service.loadTrainings();

      httpMock
        .expectOne((r) => r.url.includes("/api/trainings") && r.method === "GET")
        .flush("error", { status: 500, statusText: "Server Error" });

      expect(service.trainings()).toEqual([]);
      expect(service.loading()).toBeFalse();
      expect(service.error()).toBeTruthy();
    });

    it("should set loading to true during request", () => {
      service.loadTrainings();
      expect(service.loading()).toBeTrue();
      httpMock
        .expectOne((r) => r.url.includes("/api/trainings") && r.method === "GET")
        .flush([]);
    });
  });

  describe("startTraining()", () => {
    it("should POST to start endpoint and update activeTraining signal", () => {
      let result: TakeTrainingViewModel | undefined;
      service.startTraining(1).subscribe((r) => {
        result = r;
      });

      const req = httpMock.expectOne((r) =>
        r.url.includes("/api/trainings/1/start"),
      );
      expect(req.request.method).toBe("POST");
      req.flush(mockTakeTraining);

      expect(result).toEqual(mockTakeTraining);
      expect(service.activeTraining()).toEqual(mockTakeTraining);
    });

    it("clears any prior trainingResult synchronously before POST", () => {
      service.submitTraining(10, []).subscribe();
      httpMock
        .expectOne((r) => r.url.includes("/api/trainings/attempts/10/submit"))
        .flush(mockResult);
      expect(service.trainingResult()).toEqual(mockResult);

      service.startTraining(2).subscribe();
      expect(service.trainingResult()).toBeNull();
      httpMock
        .expectOne((r) => r.url.includes("/api/trainings/2/start"))
        .flush(mockTakeTraining);
    });
  });

  describe("submitTraining()", () => {
    it("should POST selections and update result signal, clear activeTraining", () => {
      // Seed active training
      service.startTraining(1).subscribe();
      httpMock
        .expectOne((r) => r.url.includes("/api/trainings/1/start"))
        .flush(mockTakeTraining);

      const selections: QuestionAnswerSelection[] = [
        { questionId: 1, selectedAnswerId: 1 },
        { questionId: 2, selectedAnswerId: 3 },
      ];

      let submitted: TrainingResultViewModel | undefined;
      service.submitTraining(10, selections).subscribe((r) => {
        submitted = r;
      });

      const req = httpMock.expectOne((r) =>
        r.url.includes("/api/trainings/attempts/10/submit"),
      );
      expect(req.request.method).toBe("POST");
      req.flush(mockResult);

      expect(submitted).toEqual(mockResult);
      expect(service.trainingResult()).toEqual(mockResult);
      expect(service.activeTraining()).toBeNull();
    });
  });

  describe("getResult()", () => {
    it("should GET result and update signal", () => {
      let fetched: TrainingResultViewModel | undefined;
      service.getResult(10).subscribe((r) => {
        fetched = r;
      });

      const req = httpMock.expectOne((r) =>
        r.url.includes("/api/trainings/attempts/10/result"),
      );
      expect(req.request.method).toBe("GET");
      req.flush(mockResult);

      expect(fetched).toEqual(mockResult);
      expect(service.trainingResult()).toEqual(mockResult);
    });
  });
});
